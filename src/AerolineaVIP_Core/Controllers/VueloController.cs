using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // Vuelos (MOD-02 y pantalla 18 de administración).
    //   - Buscar / Resultados / Disponibilidad: consulta pública (pantallas 5, 6 y 7).
    //   - Index / Details: consulta de la programación, también pública.
    //   - Create / Edit / Delete: exigen sesión y el permiso Vuelos.<acción> del rol.
    // Las reglas de negocio están en Vuelo_Partial.cs (incluida la búsqueda pública):
    // este controlador solo orquesta (recibe, delega, elige la vista).
    [Authorize]
    public class VueloController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.Vuelos;

        private readonly AerolineaMongoContext _context;
        private readonly ILogger<VueloController> _logger;

        public VueloController(AerolineaMongoContext context, ILogger<VueloController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // ======================= CONSULTA PÚBLICA (PANTALLAS 5, 6 Y 7) =======================

        // PANTALLA 5. GET: Vuelo/Buscar
        // El formulario de búsqueda no es una colección de Mongo: se reciben los campos
        // sueltos (sin una clase contenedora) y la validación vive en Vuelo_Partial.
        [AllowAnonymous]
        public async Task<IActionResult> Buscar(string? origen, string? destino, DateTime? fecha, int pasajeros = 1)
        {
            await CargarAeropuertosAsync(origen, destino);
            ViewData["Origen"] = origen;
            ViewData["Destino"] = destino;
            ViewData["Fecha"] = fecha;
            ViewData["Pasajeros"] = pasajeros;
            return View();
        }

        // PANTALLA 6. GET: Vuelo/Resultados
        [AllowAnonymous]
        public async Task<IActionResult> Resultados(string? origen, string? destino, DateTime? fecha, int pasajeros = 1, bool verTodos = false)
        {
            if (verTodos)
            {
                origen = null;
                destino = null;
                fecha = null;
            }

            AgregarErrores(Vuelo.ValidarBusqueda(origen, destino, fecha, pasajeros));

            await CargarAeropuertosAsync(origen, destino);
            ViewData["Fecha"] = fecha;
            ViewData["Pasajeros"] = pasajeros;

            if (!ModelState.IsValid)
            {
                ViewData["ErrorBusqueda"] = string.Join(" ", ModelState.Values
                    .SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct());
                return View(new List<Vuelo>());
            }

            try
            {
                return View(await Vuelo.BuscarAsync(_context, origen, destino, fecha, pasajeros));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al buscar vuelos.");
                ViewData["ErrorBusqueda"] = "No se pudo consultar los vuelos en este momento. Intente nuevamente.";
                return View(new List<Vuelo>());
            }
        }

        // PANTALLA 7. GET: Vuelo/Disponibilidad/5?pasajeros=2
        [AllowAnonymous]
        public async Task<IActionResult> Disponibilidad(string id, int pasajeros = 1)
        {
            if (!IdValido(id)) return NotFound();
            if (pasajeros < 1 || pasajeros > Vuelo.MaximoPasajerosBusqueda)
            {
                return BadRequest("La cantidad de pasajeros debe estar entre 1 y " + Vuelo.MaximoPasajerosBusqueda + ".");
            }

            var vuelo = await BuscarVueloAsync(id);
            if (vuelo == null || !vuelo.EsVendible) return NotFound();

            await vuelo.CargarAsientosAsync(_context);
            ViewData["Pasajeros"] = pasajeros;
            return View(vuelo);
        }

        // ======================= LISTAR Y DETALLE =======================

        // GET: Vuelo
        [AllowAnonymous]
        public async Task<IActionResult> Index()
        {
            var vuelos = await _context.Vuelos
                .Find(Builders<Vuelo>.Filter.Empty)
                .SortBy(v => v.fechaOperacion).ThenBy(v => v.frecuencia.horaSalida)
                .ToListAsync();

            await Vuelo.CargarOcupacionAsync(_context, vuelos);
            return View(vuelos);
        }

        // GET: Vuelo/Details/5
        [AllowAnonymous]
        public async Task<IActionResult> Details(string id)
        {
            if (!IdValido(id)) return NotFound();

            var vuelo = await BuscarVueloAsync(id);
            if (vuelo == null) return NotFound();

            await vuelo.CargarAsientosAsync(_context);
            return View(vuelo);
        }

        // ======================= CREAR =======================

        // GET: Vuelo/Create
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create()
        {
            var form = new Vuelo { fechaOperacion = DateTime.Today, estado = "PROGRAMADO" };
            await CargarListasAsync(form);
            return View(form);
        }

        // POST: Vuelo/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create([Bind("frecuenciaIdSql,fechaOperacion,aeronaveId,estado")] Vuelo form)
        {
            if (ModelState.IsValid)
            {
                // Las reglas de negocio y el armado del documento embebido están en Vuelo_Partial
                var (vuelo, errores) = await Vuelo.ArmarAsync(_context, form, null);
                AgregarErrores(errores);

                if (vuelo != null)
                {
                    try
                    {
                        vuelo.idSql = await _context.SiguienteIdSqlAsync(_context.Vuelos, v => v.idSql);
                        await _context.Vuelos.InsertOneAsync(vuelo);
                        TempData["Mensaje"] = "Vuelo creado correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la creación del vuelo.");
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "el vuelo"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= EDITAR =======================

        // GET: Vuelo/Edit/5
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id)
        {
            if (!IdValido(id)) return NotFound();

            var vuelo = await BuscarVueloAsync(id);
            if (vuelo == null) return NotFound();

            // Se llenan los campos del formulario con lo que ya tiene el vuelo
            vuelo.frecuenciaIdSql = vuelo.frecuencia.idSql;
            vuelo.aeronaveId = vuelo.aeronave?.aeronaveId;
            vuelo.fechaOperacion = vuelo.fechaOperacion.Date;

            await CargarListasAsync(vuelo);
            return View(vuelo);
        }

        // POST: Vuelo/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id, [Bind("_id,frecuenciaIdSql,fechaOperacion,aeronaveId,estado")] Vuelo form)
        {
            if (!IdValido(id) || id != form._id) return NotFound();

            var original = await BuscarVueloAsync(id);
            if (original == null) return NotFound();

            if (ModelState.IsValid)
            {
                var (vuelo, errores) = await Vuelo.ArmarAsync(_context, form, original);
                AgregarErrores(errores);

                if (vuelo != null)
                {
                    try
                    {
                        var resultado = await _context.Vuelos.ReplaceOneAsync(v => v._id == id, vuelo);
                        if (resultado.MatchedCount == 0) return NotFound();

                        TempData["Mensaje"] = "Vuelo actualizado correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la edición del vuelo {Id}.", id);
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "el vuelo"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= ELIMINAR =======================

        // GET: Vuelo/Delete/5
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> Delete(string id)
        {
            if (!IdValido(id)) return NotFound();

            var vuelo = await BuscarVueloAsync(id);
            if (vuelo == null) return NotFound();

            return View(vuelo);
        }

        // POST: Vuelo/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!IdValido(id)) return NotFound();

            var vuelo = await BuscarVueloAsync(id);
            if (vuelo == null) return NotFound();

            // Mongo no tiene claves foráneas: las referencias se revisan a mano
            if (await Vuelo.TieneAsignacionesAsync(_context, id) || await Vuelo.EstaEnItinerarioAsync(_context, id))
            {
                ModelState.AddModelError(string.Empty,
                    "No se puede eliminar: el vuelo tiene asientos asignados o forma parte de un itinerario.");
                return View("Delete", vuelo);
            }

            await _context.Vuelos.DeleteOneAsync(v => v._id == id);
            TempData["Mensaje"] = "Vuelo eliminado correctamente.";
            return RedirectToAction(nameof(Index));
        }

        // ======================= MÉTODOS DE APOYO (solo armado de vistas) =======================

        private async Task<Vuelo?> BuscarVueloAsync(string id) =>
            await _context.Vuelos.Find(v => v._id == id).FirstOrDefaultAsync();

        // Aeropuertos activos para los desplegables del buscador público
        private async Task CargarAeropuertosAsync(string? origen, string? destino)
        {
            var aeropuertos = await _context.Aeropuertos
                .Find(a => a.activo)
                .SortBy(a => a.localidad)
                .ToListAsync();

            var items = aeropuertos
                .Select(a => new { Codigo = a.codigoIATA, Texto = a.localidad + " (" + a.codigoIATA + ") - " + a.nombre })
                .ToList();

            ViewData["Origenes"] = new SelectList(items, "Codigo", "Texto", origen);
            ViewData["Destinos"] = new SelectList(items, "Codigo", "Texto", destino);
        }

        // Listas desplegables del formulario: frecuencias (de las rutas), aeronaves y estados
        private async Task CargarListasAsync(Vuelo form)
        {
            var rutas = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).ToListAsync();
            var frecuencias = rutas
                .SelectMany(r => r.frecuencias.Select(f => new { Ruta = r, Frecuencia = f }))
                .OrderBy(x => x.Frecuencia.diaSemana).ThenBy(x => x.Frecuencia.horaSalida)
                .Select(x => new { Id = x.Frecuencia.idSql, Texto = x.Ruta.DescribirFrecuencia(x.Frecuencia) })
                .ToList();
            ViewData["Frecuencias"] = new SelectList(frecuencias, "Id", "Texto", form.frecuenciaIdSql);

            var aeronaves = await _context.Aeronaves
                .Find(Builders<Aeronave>.Filter.Empty)
                .SortBy(a => a.matricula)
                .ToListAsync();
            ViewData["Aeronaves"] = new SelectList(
                aeronaves.Select(a => new
                {
                    Id = a._id,
                    Texto = a.matricula + " · " + a.ModeloTexto + (a.EstaDisponible ? "" : " (no disponible)")
                }),
                "Id", "Texto", form.aeronaveId);

            var estados = await _context.Catalogos
                .Find(c => c.tipo == "EstadoVuelo")
                .SortBy(c => c.descripcion)
                .ToListAsync();
            ViewData["Estados"] = new SelectList(estados, "codigo", "descripcion", form.estado);
        }
    }
}
