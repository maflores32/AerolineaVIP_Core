using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using AerolineaVIP_Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using AerolineaVIP_Core.Data;

namespace AerolineaVIP_Core.Controllers
{
    // Área administrativa: panel con accesos a los módulos (MOD-12, pantalla 17) y
    // reporte de ocupación y ventas (pantalla 21). Solo superusuario y administrador.
    // Los filtros desde/hasta/estado no son una colección de Mongo: se reciben sueltos
    // (sin una clase contenedora) y el cálculo de los indicadores vive en ServicioReportes.
    // No hereda de ControladorMongo porque no escribe en Mongo (solo consulta a través del Service).
    [Authorize(Roles = NombresRol.SuperUsuario + "," + NombresRol.Administrador)]
    public class AdminController : Controller
    {
        private readonly ServicioReportes _reportes;
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<AdminController> _logger;

        public AdminController(ServicioReportes reportes, AerolineaMongoContext context, ILogger<AdminController> logger)
        {
            _reportes = reportes;
            _context = context;
            _logger = logger;
        }

        // PANTALLA 17. GET: Admin
        public async Task<IActionResult> Index(DateTime? desde, DateTime? hasta, string? estado)
        {
            desde ??= DateTime.Today;
            hasta ??= DateTime.Today.AddDays(7);
            return await MostrarAsync("Index", desde, hasta, estado);
        }

        // PANTALLA 21. GET: Admin/Reportes
        public async Task<IActionResult> Reportes(DateTime? desde, DateTime? hasta, string? estado)
        {
            // Por defecto, el reporte mira el mes en curso hacia adelante
            desde ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            hasta ??= DateTime.Today.AddDays(30);
            return await MostrarAsync("Reportes", desde, hasta, estado);
        }

        private async Task<IActionResult> MostrarAsync(string vista, DateTime? desde, DateTime? hasta, string? estado)
        {
            var errorRango = ServicioReportes.ValidarRango(desde, hasta);
            if (errorRango != null) ModelState.AddModelError("hasta", errorRango);

            ViewData["Desde"] = desde;
            ViewData["Hasta"] = hasta;
            ViewData["Estado"] = estado;
            ViewData["RangoTexto"] = ServicioReportes.Rango(desde, hasta);

            if (!ModelState.IsValid)
            {
                ViewData["EstadosVuelo"] = new List<Catalogo>();
                return View(vista, new List<Vuelo>());
            }

            try
            {
                var r = await _reportes.CalcularAsync(desde, hasta, estado);

                ViewData["VuelosHoy"] = r.VuelosHoy;
                ViewData["ReservasPendientes"] = r.ReservasPendientes;
                ViewData["AeronavesDisponibles"] = r.AeronavesDisponibles;
                ViewData["RutasActivas"] = r.RutasActivas;
                ViewData["IngresosMesTexto"] = ServicioReportes.Moneda(r.IngresosMes);
                ViewData["IngresosEstimadosTexto"] = ServicioReportes.Moneda(r.IngresosEstimados);
                ViewData["AsientosComercializados"] = r.AsientosComercializados;
                ViewData["PorcentajeOcupacionPromedio"] = r.PorcentajeOcupacionPromedio;
                ViewData["EstadosVuelo"] = r.EstadosVuelo;

                var resumen = await Compra.ResumenComercialAsync(_context, desde!.Value, hasta!.Value);

                ViewData["Compras"] = resumen.Compras;
                ViewData["TotalCompras"] = ServicioReportes.Moneda(resumen.TotalCompras);
                ViewData["PagosAprobados"] = resumen.PagosAprobados;
                ViewData["PagosRechazados"] = resumen.PagosRechazados;
                ViewData["Canceladas"] = resumen.ReservasCanceladas;
                ViewData["NotasCredito"] = resumen.NotasCredito;
                ViewData["TotalDevuelto"] = ServicioReportes.Moneda(resumen.TotalDevuelto);
                ViewData["ComprasRecientes"] = await Compra.RecientesAsync(_context);

                return View(vista, r.Vuelos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al calcular los indicadores de la operación.");
                TempData["Error"] = "No se pudieron calcular todos los indicadores. Intente nuevamente.";
                ViewData["EstadosVuelo"] = new List<Catalogo>();
                return View(vista, new List<Vuelo>());
            }
        }
    }
}
