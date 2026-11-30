using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // CRUD de Itinerarios (parte de la pantalla 18: vuelos e itinerarios).
    // Los tramos (los vuelos en orden) van embebidos en el documento.
    // Las reglas de negocio están en Itinerario_Partial.cs: este controlador solo orquesta.
    [Authorize]
    public class ItinerarioController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.Itinerarios;

        private readonly AerolineaMongoContext _context;
        private readonly ILogger<ItinerarioController> _logger;

        public ItinerarioController(AerolineaMongoContext context, ILogger<ItinerarioController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // ======================= LISTAR Y DETALLE =======================

        // GET: Itinerario
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Index()
        {
            var itinerarios = await _context.Itinerarios
                .Find(Builders<Itinerario>.Filter.Empty)
                .SortBy(i => i.referencia)
                .ToListAsync();

            await Itinerario.CargarVuelosAsync(_context, itinerarios);
            return View(itinerarios);
        }

        // GET: Itinerario/Details/5
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Details(string id)
        {
            if (!IdValido(id)) return NotFound();

            var itinerario = await BuscarItinerarioAsync(id);
            if (itinerario == null) return NotFound();

            await itinerario.CargarVuelosAsync(_context);
            return View(itinerario);
        }

        // ======================= CREAR =======================

        // GET: Itinerario/Create
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create()
        {
            var form = new Itinerario { estado = "ACTIVO" };
            await CargarListasAsync(form);
            return View(form);
        }

        // POST: Itinerario/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create([Bind("referencia,nombre,estado,vuelosSeleccionados")] Itinerario form)
        {
            if (ModelState.IsValid)
            {
                var (itinerario, errores) = await Itinerario.ArmarAsync(_context, form, null);
                AgregarErrores(errores);

                if (itinerario != null)
                {
                    try
                    {
                        itinerario.idSql = await _context.SiguienteIdSqlAsync(_context.Itinerarios, i => i.idSql);
                        await _context.Itinerarios.InsertOneAsync(itinerario);
                        TempData["Mensaje"] = "Itinerario creado correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la creación del itinerario.");
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "el itinerario"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= EDITAR =======================

        // GET: Itinerario/Edit/5
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id)
        {
            if (!IdValido(id)) return NotFound();

            var itinerario = await BuscarItinerarioAsync(id);
            if (itinerario == null) return NotFound();

            itinerario.LlenarFormulario();
            await CargarListasAsync(itinerario);
            return View(itinerario);
        }

        // POST: Itinerario/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id, [Bind("_id,referencia,nombre,estado,vuelosSeleccionados")] Itinerario form)
        {
            if (!IdValido(id) || id != form._id) return NotFound();

            var original = await BuscarItinerarioAsync(id);
            if (original == null) return NotFound();

            if (ModelState.IsValid)
            {
                var (itinerario, errores) = await Itinerario.ArmarAsync(_context, form, original);
                AgregarErrores(errores);

                if (itinerario != null)
                {
                    try
                    {
                        var resultado = await _context.Itinerarios.ReplaceOneAsync(i => i._id == id, itinerario);
                        if (resultado.MatchedCount == 0) return NotFound();

                        TempData["Mensaje"] = "Itinerario actualizado correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la edición del itinerario {Id}.", id);
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "el itinerario"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= ELIMINAR =======================

        // GET: Itinerario/Delete/5
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> Delete(string id)
        {
            if (!IdValido(id)) return NotFound();

            var itinerario = await BuscarItinerarioAsync(id);
            if (itinerario == null) return NotFound();

            await itinerario.CargarVuelosAsync(_context);
            return View(itinerario);
        }

        // POST: Itinerario/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!IdValido(id)) return NotFound();

            var itinerario = await BuscarItinerarioAsync(id);
            if (itinerario == null) return NotFound();

            await _context.Itinerarios.DeleteOneAsync(i => i._id == id);
            TempData["Mensaje"] = "Itinerario eliminado correctamente.";
            return RedirectToAction(nameof(Index));
        }

        // ======================= MÉTODOS DE APOYO =======================

        private async Task<Itinerario?> BuscarItinerarioAsync(string id) =>
            await _context.Itinerarios.Find(i => i._id == id).FirstOrDefaultAsync();

        // Vuelos disponibles para armar los tramos y estados del catálogo
        private async Task CargarListasAsync(Itinerario form)
        {
            var vuelos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Ne(v => v.estado, "CANCELADO"))
                .SortBy(v => v.fechaOperacion).ThenBy(v => v.frecuencia.horaSalida)
                .ToListAsync();

            ViewData["Vuelos"] = vuelos
                .Select(v => new SelectListItem
                {
                    Value = v._id,
                    Text = v.FechaTexto + " · " + v.RutaTexto + " · " + v.HorarioTexto,
                    Selected = form.vuelosSeleccionados.Contains(v._id)
                })
                .ToList();

            var estados = await _context.Catalogos
                .Find(c => c.tipo == "EstadoItinerario")
                .SortBy(c => c.descripcion)
                .ToListAsync();

            ViewData["Estados"] = new SelectList(estados, "codigo", "descripcion", form.estado);
        }
    }
}
