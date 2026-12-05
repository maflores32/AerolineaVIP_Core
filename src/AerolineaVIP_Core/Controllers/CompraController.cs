using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // Compras (pantalla 11: pago simulado; pantalla 12: confirmación de compra;
    // pantalla 16: comprobantes, embebidos dentro de cada compra).
    // Las reglas de negocio están en Compra_Partial.cs (incluida la simulación del pago y
    // la confirmación de la reserva/asignaciones); este controlador solo orquesta.
    [Authorize]
    public class CompraController : ControladorMongo
    {
        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<CompraController> _logger;

        public CompraController(AerolineaMongoContext context, UserManager<IdentityUser> userManager, ILogger<CompraController> logger)
        {
            _context = context;
            _userManager = userManager;
            _logger = logger;
        }

        private bool EsStaff() =>
            User.IsInRole(NombresRol.Counter) || User.IsInRole(NombresRol.Administrador) || User.IsInRole(NombresRol.SuperUsuario);

        // ======================= PANTALLA 11: PAGO SIMULADO =======================

        // GET: Compra/Pagar/5   (5 = reservaId)
        [AutorizarPermiso(ModulosPermiso.Compras, AccionesPermiso.Crear)]
        public async Task<IActionResult> Pagar(string reservaId)
        {
            await Reserva.ExpirarPendientesAsync(_context);

            if (!IdValido(reservaId)) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == reservaId).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User)) return Forbid();
            if (reserva.estado != Reserva.EstadoPendiente)
            {
                TempData["Error"] = "Esta reserva ya no está pendiente de pago.";
                return RedirectToAction("Details", "Reserva", new { id = reservaId });
            }

            var asignaciones = await Asignacion.DeReservaAsync(_context, reservaId);
            var vuelo = asignaciones.Count > 0
                ? await _context.Vuelos.Find(v => v._id == asignaciones[0].vueloId).FirstOrDefaultAsync()
                : null;

            await CargarCatalogosPagoAsync();
            ViewData["Asignaciones"] = asignaciones;
            ViewData["Vuelo"] = vuelo;
            ViewData["Total"] = Asignacion.CalcularTotal(asignaciones);
            ViewData["Clave"] = Guid.NewGuid().ToString();

            return View(reserva);
        }

        // POST: Compra/Procesar
        [HttpPost, ValidateAntiForgeryToken]
        [AutorizarPermiso(ModulosPermiso.Compras, AccionesPermiso.Crear)]
        public async Task<IActionResult> Procesar(
            string reservaId, string metodoPagoCodigo, string marcaTarjetaCodigo,
            string nombreTitular, string numeroTarjeta, string cvv,string claveIdempotencia)
        {
            await Reserva.ExpirarPendientesAsync(_context);

            if (!IdValido(reservaId)) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == reservaId).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User)) return Forbid();

            var (compra, errores) = await Compra.ProcesarPagoAsync(
                _context, reservaId, metodoPagoCodigo, marcaTarjetaCodigo, nombreTitular, numeroTarjeta, cvv, claveIdempotencia);

            if (compra != null && compra.estado == Compra.EstadoPagada)
            {
                TempData["Mensaje"] = "Pago aprobado. Sus asientos quedaron confirmados.";
                return RedirectToAction(nameof(Confirmacion), new { id = compra._id });
            }

            // Formulario inválido o pago rechazado por el banco simulado: se vuelve al pago
            TempData["ErrorPago"] = errores.Count > 0
                ? string.Join(" ", errores.Select(e => e.ErrorMessage))
                : "No se pudo procesar el pago. Intente nuevamente.";
            return RedirectToAction(nameof(Pagar), new { reservaId });
        }

        // ======================= PANTALLA 12: CONFIRMACIÓN DE COMPRA =======================

        // GET: Compra/Confirmacion/5   (5 = compraId)
        [AutorizarPermiso(ModulosPermiso.Compras, AccionesPermiso.Ver)]
        public async Task<IActionResult> Confirmacion(string id)
        {
            if (!IdValido(id)) return NotFound();

            var compra = await _context.Compras.Find(c => c._id == id).FirstOrDefaultAsync();
            if (compra == null) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == compra.reservaId).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User)) return Forbid();

            var asignaciones = await Asignacion.DeReservaAsync(_context, reserva._id);
            var pasajeros = asignaciones.Count == 0
                ? new List<Pasajero>()
                : await _context.Pasajeros.Find(Builders<Pasajero>.Filter.In(p => p._id, asignaciones.Select(a => a.pasajeroId))).ToListAsync();
            var vuelo = asignaciones.Count > 0
                ? await _context.Vuelos.Find(v => v._id == asignaciones[0].vueloId).FirstOrDefaultAsync()
                : null;

            ViewData["Reserva"] = reserva;
            ViewData["Asignaciones"] = asignaciones;
            ViewData["PasajerosPorId"] = pasajeros.ToDictionary(p => p._id);
            ViewData["Vuelo"] = vuelo;
            return View(compra);
        }

        // ======================= PANTALLA 16: COMPROBANTES =======================

        // GET: Compra/Comprobantes?codigoReserva=RV00000001
        [AutorizarPermiso(ModulosPermiso.Comprobantes, AccionesPermiso.Ver)]
        public async Task<IActionResult> Comprobantes(string? codigoReserva)
        {
            var esStaff = EsStaff();
            var usuarioId = esStaff ? null : _userManager.GetUserId(User);

            var compras = await Compra.ObtenerComprasConComprobantesAsync(_context, usuarioId, codigoReserva);

            var reservas = compras.Count == 0
                ? new List<Reserva>()
                : await _context.Reservas.Find(Builders<Reserva>.Filter.In(r => r._id, compras.Select(c => c.reservaId).Distinct())).ToListAsync();

            ViewData["ReservasPorId"] = reservas.ToDictionary(r => r._id);
            ViewData["CodigoBuscado"] = codigoReserva;
            return View(compras);
        }

        // GET: Compra/Comprobante/5?numero=1   (5 = compraId, numero = idSql del comprobante embebido)
        [AutorizarPermiso(ModulosPermiso.Comprobantes, AccionesPermiso.Ver)]
        public async Task<IActionResult> Comprobante(string id, int numero)
        {
            if (!IdValido(id)) return NotFound();

            var compra = await _context.Compras.Find(c => c._id == id).FirstOrDefaultAsync();
            if (compra == null) return NotFound();

            var comprobante = compra.comprobantes.FirstOrDefault(c => c.idSql == numero);
            if (comprobante == null) return NotFound();

            var reserva = await _context.Reservas.Find(r => r._id == compra.reservaId).FirstOrDefaultAsync();
            if (reserva == null) return NotFound();
            if (!EsStaff() && reserva.usuarioId != _userManager.GetUserId(User)) return Forbid();

            var emisor = await DatosEmisor.ObtenerAsync(_context);
            var pago = compra.pagos.FirstOrDefault(p => p.estado == Compra.EstadoPagoAprobado);

            ViewData["Reserva"] = reserva;
            ViewData["Comprobante"] = comprobante;
            ViewData["Pago"] = pago;
            ViewData["Emisor"] = emisor;
            return View(compra);
        }

        // ======================= MÉTODOS DE APOYO (solo armado de vistas) =======================

        private async Task CargarCatalogosPagoAsync()
        {
            var metodos = await _context.Catalogos.Find(c => c.tipo == "MetodoPago" && c.activo == true).SortBy(c => c.descripcion).ToListAsync();
            var marcas = await _context.Catalogos.Find(c => c.tipo == "MarcaTarjeta" && c.activa == true).SortBy(c => c.descripcion).ToListAsync();
            ViewData["Metodos"] = new SelectList(metodos, "codigo", "descripcion");
            ViewData["Marcas"] = new SelectList(marcas, "codigo", "descripcion");
        }
    }
}
