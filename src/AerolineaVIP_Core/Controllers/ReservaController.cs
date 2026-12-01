using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;
using System.ComponentModel.DataAnnotations;

namespace AerolineaVIP_Core.Controllers
{
    // Reservas (pantallas 8 a 10: selección de asiento, datos de pasajero y creación de la
    // reserva; pantallas 13 y 14: mis reservas / gestión y cancelación).
    // Las reglas de negocio están en Reserva_Partial.cs, Asignacion_Partial.cs y Pasajero_Partial.cs:
    // este controlador solo orquesta (recibe, delega, elige la vista) y verifica la propiedad
    // del recurso cuando el rol es Pasajero (ver comentario de PermisosPredeterminados.Para).
    [Authorize]
    public class ReservaController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.Reservas;

        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<ReservaController> _logger;

        public ReservaController(AerolineaMongoContext context, UserManager<IdentityUser> userManager, ILogger<ReservaController> logger)
        {
            _context = context;
            _userManager = userManager;
            _logger = logger;
        }

        private bool EsStaff() =>
            User.IsInRole(NombresRol.Counter) || User.IsInRole(NombresRol.Administrador) || User.IsInRole(NombresRol.SuperUsuario);

        // ======================= PANTALLA 8: SELECCIÓN DE ASIENTO =======================

        // GET: Reserva/Seleccionar?vueloId=...&pasajeros=2
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Seleccionar(string vueloId, int pasajeros = 1)
        {
            if (!IdValido(vueloId)) return NotFound();

            var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
            if (vuelo == null || !vuelo.EsVendible || vuelo.aeronave == null) return NotFound();

            await vuelo.CargarAsientosAsync(_context);
            ViewData["Pasajeros"] = pasajeros is >= 1 and <= Vuelo.MaximoPasajerosBusqueda ? pasajeros : 1;
            return View(vuelo);
        }

        // ======================= PANTALLA 9: DATOS DE PASAJERO POR ASIENTO =======================

        // POST: Reserva/Pasajeros (desde el formulario de selección de asientos)
        [HttpPost, ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Pasajeros(string vueloId, List<int> asientos, int pasajeros = 1)
        {
            if (!IdValido(vueloId)) return NotFound();

            var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
            if (vuelo == null || !vuelo.EsVendible || vuelo.aeronave == null) return NotFound();

            if (asientos == null || asientos.Count == 0 || asientos.Count != pasajeros)
            {
                TempData["ErrorAsientos"] = $"Debe seleccionar exactamente {pasajeros} asiento(s) para continuar.";
                return RedirectToAction(nameof(Seleccionar), new { vueloId, pasajeros });
            }

            await vuelo.CargarAsientosAsync(_context);
            var ocupados = vuelo.Asientos.Where(a => a.Ocupado).Select(a => a.NumeroAsiento).ToHashSet();
            if (asientos.Any(ocupados.Contains))
            {
                TempData["ErrorAsientos"] = "Alguno de los asientos elegidos ya fue ocupado por otra persona. Elija otros.";
                return RedirectToAction(nameof(Seleccionar), new { vueloId, pasajeros });
            }

            await PrepararFormularioPasajerosAsync(vuelo, asientos);
            var filas = asientos.Select(_ => new Pasajero()).ToList();
            return View(filas);
        }

        // ======================= PANTALLA 10: CREACIÓN DE LA RESERVA =======================

        // POST: Reserva/Crear (desde el formulario de datos de pasajeros)
        [HttpPost, ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Crear(string vueloId, List<int> asientos, List<Pasajero> pasajeros)
        {
            if (!IdValido(vueloId)) return NotFound();

            var usuarioId = _userManager.GetUserId(User)!;
            asientos ??= new List<int>();
            pasajeros ??= new List<Pasajero>();

            Reserva? reserva = null;
            if (ModelState.IsValid)
            {
                List<ValidationResult> errores;
                (reserva, _, errores) = await Reserva.CrearAsync(_context, usuarioId, vueloId, asientos, pasajeros);
                AgregarErrores(errores);
            }

            if (reserva == null)
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo != null && vuelo.aeronave != null)
                {
                    await vuelo.CargarAsientosAsync(_context);
                    await PrepararFormularioPasajerosAsync(vuelo, asientos);
                }
                return View("Pasajeros", pasajeros);
            }

            TempData["Mensaje"] = "Reserva registrada correctamente. Código: " + reserva.codigoReserva;
            return RedirectToAction(nameof(Details), new { id = reserva._id });
        }

        // ======================= PANTALLA 13: MIS RESERVAS / GESTIÓN =======================

        // GET: Reserva/Mis?estado=PENDIENTE
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Mis(string? estado)
        {
            var esStaff = EsStaff();
            var usuarioId = esStaff ? null : _userManager.GetUserId(User);

            var reservas = await _context.Reservas
                .Find(Reserva.ArmarFiltro(usuarioId, estado))
                .SortByDescending(r => r.fechaCreacion)
                .ToListAsync();

            // Para mostrar el primer vuelo de cada reserva en la tabla (sin un ViewModel:
            // son las mismas entidades Asignacion y Vuelo, repartidas en diccionarios)
            var reservaIds = reservas.Select(r => r._id).ToList();
            var asignaciones = reservaIds.Count == 0
                ? new List<Asignacion>()
                : await _context.Asignaciones.Find(Builders<Asignacion>.Filter.In(a => a.reservaId, reservaIds)).ToListAsync();

            var vuelos = asignaciones.Count == 0
                ? new List<Vuelo>()
                : await _context.Vuelos.Find(Builders<Vuelo>.Filter.In(v => v._id, asignaciones.Select(a => a.vueloId).Distinct())).ToListAsync();

            ViewData["AsignacionesPorReserva"] = asignaciones.GroupBy(a => a.reservaId).ToDictionary(g => g.Key, g => g.ToList());
            ViewData["VuelosPorId"] = vuelos.ToDictionary(v => v._id);
            ViewData["EsStaff"] = esStaff;
            ViewData["Estado"] = estado;
            return View(reservas);
        }

        // ======================= PANTALLA 14: GESTIÓN Y CANCELACIÓN =======================

        // GET: Reserva/Details/5
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Details(string id)
        {
            if (!IdValido(id)) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == id).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User)) return Forbid();

            var asignaciones = await Asignacion.DeReservaAsync(_context, id);
            var pasajeros = asignaciones.Count == 0
                ? new List<Pasajero>()
                : await _context.Pasajeros.Find(Builders<Pasajero>.Filter.In(p => p._id, asignaciones.Select(a => a.pasajeroId))).ToListAsync();
            var vuelo = asignaciones.Count > 0
                ? await _context.Vuelos.Find(v => v._id == asignaciones[0].vueloId).FirstOrDefaultAsync()
                : null;

            ViewData["Asignaciones"] = asignaciones;
            ViewData["PasajerosPorId"] = pasajeros.ToDictionary(p => p._id);
            ViewData["Vuelo"] = vuelo;
            ViewData["EsStaff"] = EsStaff();
            return View(reserva);
        }

        // POST: Reserva/Cancelar/5
        [HttpPost, ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Cancelar(string id)
        {
            if (!IdValido(id)) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == id).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User)) return Forbid();

            var errores = await Reserva.CancelarAsync(_context, reserva);
            TempData[errores.Count > 0 ? "Error" : "Mensaje"] = errores.Count > 0
                ? string.Join(" ", errores.Select(e => e.ErrorMessage))
                : "Reserva cancelada. Los asientos quedaron liberados.";

            return RedirectToAction(nameof(Details), new { id });
        }

        // ======================= MÉTODOS DE APOYO (solo armado de vistas) =======================

        private async Task PrepararFormularioPasajerosAsync(Vuelo vuelo, List<int> asientos)
        {
            var porNumero = vuelo.Asientos.ToDictionary(a => a.NumeroAsiento);
            ViewData["Vuelo"] = vuelo;
            ViewData["Asientos"] = asientos;
            ViewData["AsientosElegidos"] = asientos.Select(n => porNumero.GetValueOrDefault(n)).ToList();

            var tipos = await _context.Catalogos
                .Find(c => c.tipo == "TipoDocumentoIdentidad")
                .SortBy(c => c.descripcion)
                .ToListAsync();
            ViewData["TiposDocumento"] = new SelectList(tipos, "codigo", "descripcion");
        }
    }
}
