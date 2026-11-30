using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // CRUD de Rutas y de sus frecuencias embebidas (días y horarios de operación).
    // Las reglas de negocio están en Ruta_Partial.cs: este controlador solo orquesta.
    [Authorize]
    public class RutaController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.Rutas;

        private readonly AerolineaMongoContext _context;
        private readonly ILogger<RutaController> _logger;

        public RutaController(AerolineaMongoContext context, ILogger<RutaController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // ======================= LISTAR Y DETALLE =======================

        // GET: Ruta
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Index()
        {
            var rutas = await _context.Rutas
                .Find(Builders<Ruta>.Filter.Empty)
                .SortBy(r => r.origen.codigoIATA).ThenBy(r => r.destino.codigoIATA)
                .ToListAsync();

            return View(rutas);
        }

        // GET: Ruta/Details/5
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Details(string id)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            return View(ruta);
        }

        // ======================= CREAR =======================

        // GET: Ruta/Create
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create()
        {
            var form = new Ruta { activa = true };
            await CargarListasAsync(form);
            return View(form);
        }

        // POST: Ruta/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create([Bind("origenId,destinoId,tarifaReferencial,activa")] Ruta form)
        {
            if (ModelState.IsValid)
            {
                var (ruta, errores) = await Ruta.ArmarAsync(_context, form, null);
                AgregarErrores(errores);

                if (ruta != null)
                {
                    try
                    {
                        ruta.idSql = await _context.SiguienteIdSqlAsync(_context.Rutas, r => r.idSql);
                        await _context.Rutas.InsertOneAsync(ruta);
                        TempData["Mensaje"] = "Ruta creada correctamente. Agregue sus frecuencias (días y horarios).";
                        return RedirectToAction(nameof(Details), new { id = ruta._id });
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la creación de la ruta.");
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "la ruta"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= EDITAR =======================

        // GET: Ruta/Edit/5
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            ruta.origenId = ruta.origen.aeropuertoId;
            ruta.destinoId = ruta.destino.aeropuertoId;

            await CargarListasAsync(ruta);
            return View(ruta);
        }

        // POST: Ruta/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id, [Bind("_id,origenId,destinoId,tarifaReferencial,activa")] Ruta form)
        {
            if (!IdValido(id) || id != form._id) return NotFound();

            var original = await BuscarRutaAsync(id);
            if (original == null) return NotFound();

            if (ModelState.IsValid)
            {
                var (ruta, errores) = await Ruta.ArmarAsync(_context, form, original);
                AgregarErrores(errores);

                if (ruta != null)
                {
                    try
                    {
                        var resultado = await _context.Rutas.ReplaceOneAsync(r => r._id == id, ruta);
                        if (resultado.MatchedCount == 0) return NotFound();

                        TempData["Mensaje"] = "Ruta actualizada correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la edición de la ruta {Id}.", id);
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "la ruta"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= ELIMINAR =======================

        // GET: Ruta/Delete/5
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> Delete(string id)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            return View(ruta);
        }

        // POST: Ruta/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            if (await Ruta.TieneVuelosAsync(_context, id))
            {
                ModelState.AddModelError(string.Empty,
                    "No se puede eliminar: la ruta tiene vuelos programados. Puede desactivarla desde Editar.");
                return View("Delete", ruta);
            }

            await _context.Rutas.DeleteOneAsync(r => r._id == id);
            TempData["Mensaje"] = "Ruta eliminada correctamente.";
            return RedirectToAction(nameof(Index));
        }

        // ======================= FRECUENCIAS EMBEBIDAS =======================

        // POST: Ruta/AgregarFrecuencia/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> AgregarFrecuencia(string id, int diaSemana, string? horaSalida, string? horaLlegada)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            var siguiente = await Ruta.SiguienteFrecuenciaIdSqlAsync(_context);
            var errores = ruta.AgregarFrecuencia(diaSemana, horaSalida, horaLlegada, siguiente);

            if (errores.Count > 0)
            {
                TempData["Error"] = string.Join(" ", errores.Select(e => e.ErrorMessage));
                return RedirectToAction(nameof(Details), new { id });
            }

            await GuardarFrecuenciasAsync(ruta, "Frecuencia agregada correctamente.", "agregar");
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Ruta/QuitarFrecuencia/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> QuitarFrecuencia(string id, int frecuenciaIdSql)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            // Una frecuencia con vuelos programados no se elimina: se desactiva
            if (await Ruta.FrecuenciaEnUsoAsync(_context, frecuenciaIdSql))
            {
                TempData["Error"] = "La frecuencia tiene vuelos programados: desactívela en lugar de eliminarla.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (!ruta.QuitarFrecuencia(frecuenciaIdSql)) return NotFound();

            await GuardarFrecuenciasAsync(ruta, "Frecuencia eliminada correctamente.", "eliminar");
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Ruta/CambiarEstadoFrecuencia/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> CambiarEstadoFrecuencia(string id, int frecuenciaIdSql, bool activa)
        {
            if (!IdValido(id)) return NotFound();

            var ruta = await BuscarRutaAsync(id);
            if (ruta == null) return NotFound();

            if (!ruta.CambiarEstadoFrecuencia(frecuenciaIdSql, activa)) return NotFound();

            await GuardarFrecuenciasAsync(ruta,
                activa ? "Frecuencia activada." : "Frecuencia desactivada.", "actualizar");
            return RedirectToAction(nameof(Details), new { id });
        }

        // ======================= MÉTODOS DE APOYO =======================

        private async Task<Ruta?> BuscarRutaAsync(string id) =>
            await _context.Rutas.Find(r => r._id == id).FirstOrDefaultAsync();

        // Guarda solo el arreglo de frecuencias de la ruta
        private async Task GuardarFrecuenciasAsync(Ruta ruta, string mensajeExito, string accion)
        {
            try
            {
                await _context.Rutas.UpdateOneAsync(
                    r => r._id == ruta._id,
                    Builders<Ruta>.Update.Set(r => r.frecuencias, ruta.frecuencias));
                TempData["Mensaje"] = mensajeExito;
            }
            catch (MongoWriteException ex)
            {
                _logger.LogWarning(ex, "MongoDB rechazó {Accion} la frecuencia de la ruta {Id}.", accion, ruta._id);
                TempData["Error"] = MensajeMongo(ex, "la frecuencia");
            }
        }

        // Aeropuertos activos para los desplegables de origen y destino
        private async Task CargarListasAsync(Ruta form)
        {
            var aeropuertos = await _context.Aeropuertos
                .Find(a => a.activo)
                .SortBy(a => a.localidad)
                .ToListAsync();

            var items = aeropuertos
                .Select(a => new { Id = a._id, Texto = a.localidad + " (" + a.codigoIATA + ") - " + a.nombre })
                .ToList();

            ViewData["Origenes"] = new SelectList(items, "Id", "Texto", form.origenId);
            ViewData["Destinos"] = new SelectList(items, "Id", "Texto", form.destinoId);
        }
    }
}
