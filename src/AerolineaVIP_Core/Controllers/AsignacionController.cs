using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // Asignaciones (reserva + pasajero + vuelo; check-in embebido, pantalla 15).
    // Las asignaciones en sí se crean y cancelan desde ReservaController (son parte de la
    // misma operación de reservar/cancelar); este controlador cubre lo propio de la colección
    // asignaciones que el pasajero opera por su cuenta: el check-in.
    // Las reglas de negocio están en Asignacion_Partial.cs.
    [Authorize]
    public class AsignacionController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.CheckIn;

        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<AsignacionController> _logger;

        public AsignacionController(AerolineaMongoContext context, UserManager<IdentityUser> userManager, ILogger<AsignacionController> logger)
        {
            _context = context;
            _userManager = userManager;
            _logger = logger;
        }

        private bool EsStaff() =>
            User.IsInRole(NombresRol.Counter) || User.IsInRole(NombresRol.Administrador) || User.IsInRole(NombresRol.SuperUsuario);

        // ======================= PANTALLA 15: WEB CHECK-IN =======================

        // GET: Asignacion/CheckIn?codigoReserva=RV00000001
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> CheckIn(string? codigoReserva)
        {
            ViewData["CodigoBuscado"] = codigoReserva;

            if (string.IsNullOrWhiteSpace(codigoReserva))
            {
                return View((Reserva?)null);
            }

            var reserva = await _context.Reservas.Find(r => r.codigoReserva == codigoReserva.Trim()).FirstOrDefaultAsync();
            if (reserva == null)
            {
                TempData["ErrorCheckIn"] = "No se encontró ninguna reserva con ese código.";
                return View((Reserva?)null);
            }

            // Un pasajero solo puede hacer check-in de sus propias reservas
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User))
            {
                return Forbid();
            }

            if (reserva.estado != Reserva.EstadoConfirmada)
            {
                ViewData["ErrorCheckIn"] = "El check-in solo está disponible para reservas CONFIRMADAS (con la compra ya pagada).";
                return View(reserva);
            }

            var asignaciones = await Asignacion.DeReservaAsync(_context, reserva._id);
            var vuelo = asignaciones.Count > 0
                ? await _context.Vuelos.Find(v => v._id == asignaciones[0].vueloId).FirstOrDefaultAsync()
                : null;

            var pasajeros = asignaciones.Count == 0
                ? new List<Pasajero>()
                : await _context.Pasajeros.Find(Builders<Pasajero>.Filter.In(p => p._id, asignaciones.Select(a => a.pasajeroId))).ToListAsync();

            ViewData["Asignaciones"] = asignaciones;
            ViewData["PasajerosPorId"] = pasajeros.ToDictionary(p => p._id);
            ViewData["Vuelo"] = vuelo;
            ViewData["VentanaAbierta"] = vuelo != null && Asignacion.VentanaCheckInAbierta(vuelo);
            return View(reserva);
        }

        // POST: Asignacion/RegistrarCheckIn
        [HttpPost, ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> RegistrarCheckIn(string asignacionId, string codigoReserva)
        {
            if (!IdValido(asignacionId)) return NotFound();

            var asignacion = await _context.Asignaciones.Find(a => a._id == asignacionId).FirstOrDefaultAsync();
            if (asignacion == null) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == asignacion.reservaId).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User))
            {
                return Forbid();
            }

            var vuelo = await _context.Vuelos.Find(v => v._id == asignacion.vueloId).FirstOrDefaultAsync();
            if (vuelo == null) return NotFound();

            var errores = await Asignacion.RegistrarCheckInAsync(_context, asignacionId, vuelo);
            TempData[errores.Count > 0 ? "ErrorCheckIn" : "MensajeCheckIn"] = errores.Count > 0
                ? string.Join(" ", errores.Select(e => e.ErrorMessage))
                : "Check-in completado correctamente.";

            return RedirectToAction(nameof(CheckIn), new { codigoReserva });
        }
    }
}
