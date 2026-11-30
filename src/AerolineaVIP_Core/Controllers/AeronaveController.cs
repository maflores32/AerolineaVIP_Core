using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // CRUD de Aeronaves (pantalla 19). El modelo y los asientos van embebidos en el documento.
    // Las reglas de negocio están en Aeronave_Partial.cs: este controlador solo orquesta.
    [Authorize]
    public class AeronaveController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.Aeronaves;

        private readonly AerolineaMongoContext _context;
        private readonly ILogger<AeronaveController> _logger;

        public AeronaveController(AerolineaMongoContext context, ILogger<AeronaveController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // ======================= LISTAR Y DETALLE =======================

        // GET: Aeronave
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Index()
        {
            var aeronaves = await _context.Aeronaves
                .Find(Builders<Aeronave>.Filter.Empty)
                .SortBy(a => a.matricula)
                .ToListAsync();

            return View(aeronaves);
        }

        // GET: Aeronave/Details/5
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Details(string id)
        {
            if (!IdValido(id)) return NotFound();

            var aeronave = await BuscarAeronaveAsync(id);
            if (aeronave == null) return NotFound();

            // Vuelos ya programados con esta aeronave (RF-019: asignaciones de la flota)
            ViewData["Vuelos"] = await _context.Vuelos
                .Find(v => v.aeronave!.aeronaveId == id)
                .SortBy(v => v.fechaOperacion)
                .Limit(20)
                .ToListAsync();

            return View(aeronave);
        }

        // ======================= CREAR =======================

        // GET: Aeronave/Create
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create()
        {
            var form = new Aeronave
            {
                estado = "DISPONIBLE",
                modeloFabricante = "Embraer",
                modeloNombre = "Phenom 300E",
                modeloCapacidad = Aeronave.CapacidadMaxima
            };

            await CargarListasAsync(form);
            return View(form);
        }

        // POST: Aeronave/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create([Bind("matricula,estado,modeloFabricante,modeloNombre,modeloCapacidad")] Aeronave form)
        {
            if (ModelState.IsValid)
            {
                var (aeronave, errores) = await Aeronave.ArmarAsync(_context, form, null);
                AgregarErrores(errores);

                if (aeronave != null)
                {
                    try
                    {
                        aeronave.idSql = await _context.SiguienteIdSqlAsync(_context.Aeronaves, a => a.idSql);
                        await _context.Aeronaves.InsertOneAsync(aeronave);
                        TempData["Mensaje"] = $"Aeronave creada correctamente con {aeronave.TotalAsientos} asientos.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la creación de la aeronave.");
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "la aeronave"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= EDITAR =======================

        // GET: Aeronave/Edit/5
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id)
        {
            if (!IdValido(id)) return NotFound();

            var aeronave = await BuscarAeronaveAsync(id);
            if (aeronave == null) return NotFound();

            aeronave.LlenarFormulario();
            await CargarListasAsync(aeronave);
            return View(aeronave);
        }

        // POST: Aeronave/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id, [Bind("_id,matricula,estado,modeloFabricante,modeloNombre,modeloCapacidad")] Aeronave form)
        {
            if (!IdValido(id) || id != form._id) return NotFound();

            var original = await BuscarAeronaveAsync(id);
            if (original == null) return NotFound();

            if (ModelState.IsValid)
            {
                var (aeronave, errores) = await Aeronave.ArmarAsync(_context, form, original);
                AgregarErrores(errores);

                if (aeronave != null)
                {
                    try
                    {
                        var resultado = await _context.Aeronaves.ReplaceOneAsync(a => a._id == id, aeronave);
                        if (resultado.MatchedCount == 0) return NotFound();

                        TempData["Mensaje"] = "Aeronave actualizada correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la edición de la aeronave {Id}.", id);
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "la aeronave"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= ELIMINAR =======================

        // GET: Aeronave/Delete/5
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> Delete(string id)
        {
            if (!IdValido(id)) return NotFound();

            var aeronave = await BuscarAeronaveAsync(id);
            if (aeronave == null) return NotFound();

            return View(aeronave);
        }

        // POST: Aeronave/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!IdValido(id)) return NotFound();

            var aeronave = await BuscarAeronaveAsync(id);
            if (aeronave == null) return NotFound();

            if (await Aeronave.TieneVuelosAsync(_context, id))
            {
                ModelState.AddModelError(string.Empty,
                    "No se puede eliminar: la aeronave está asignada a vuelos. Puede cambiar su estado a NO_DISPONIBLE desde Editar.");
                return View("Delete", aeronave);
            }

            await _context.Aeronaves.DeleteOneAsync(a => a._id == id);
            TempData["Mensaje"] = "Aeronave eliminada correctamente.";
            return RedirectToAction(nameof(Index));
        }

        // ======================= MÉTODOS DE APOYO =======================

        private async Task<Aeronave?> BuscarAeronaveAsync(string id) =>
            await _context.Aeronaves.Find(a => a._id == id).FirstOrDefaultAsync();

        private async Task CargarListasAsync(Aeronave form)
        {
            var estados = await _context.Catalogos
                .Find(c => c.tipo == "EstadoAeronave")
                .SortBy(c => c.descripcion)
                .ToListAsync();

            ViewData["Estados"] = new SelectList(estados, "codigo", "descripcion", form.estado);
        }
    }
}
