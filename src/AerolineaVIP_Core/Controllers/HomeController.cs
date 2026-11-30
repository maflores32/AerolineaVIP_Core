using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;
using System.Diagnostics;

namespace AerolineaVIP_Core.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly AerolineaMongoContext _context;

        public HomeController(ILogger<HomeController> logger, UserManager<IdentityUser> userManager, AerolineaMongoContext context)
        {
            _logger = logger;
            _userManager = userManager;
            _context = context;
        }

        //******************** PANTALLA 1: inicio con el buscador de vuelos ********************
        public async Task<IActionResult> Index()
        {
            var origenes = new List<SelectListItem>();
            var destinos = new List<SelectListItem>();

            try
            {
                var aeropuertos = await _context.Aeropuertos
                    .Find(a => a.activo)
                    .SortBy(a => a.localidad)
                    .ToListAsync();

                origenes = aeropuertos
                    .Select(a => new SelectListItem
                    {
                        Value = a.codigoIATA,
                        Text = a.localidad + " (" + a.codigoIATA + ")",
                        Selected = a.codigoIATA == "UIO"
                    })
                    .ToList();

                // Destinos del origen que aparece seleccionado al abrir la página
                var inicial = origenes.FirstOrDefault(o => o.Selected)?.Value ?? origenes.FirstOrDefault()?.Value;
                destinos = (await Ruta.ObtenerDestinosAsync(_context, inicial))
                    .Select(d => new SelectListItem { Value = d.codigoIATA, Text = d.localidad + " (" + d.codigoIATA + ")" })
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudieron cargar los aeropuertos del buscador de inicio.");
                TempData["Error"] = "No se pudieron cargar los destinos. Intente nuevamente más tarde.";
            }

            ViewData["Origenes"] = origenes;
            ViewData["Destinos"] = destinos;
            return View();
        }

        // Destinos alcanzables desde un origen; lo consulta el buscador de la pantalla 1 (jQuery)
        [HttpGet]
        public async Task<IActionResult> Destinos(string? origen)
        {
            try
            {
                var destinos = await Ruta.ObtenerDestinosAsync(_context, origen);
                return Json(destinos.Select(d => new { codigo = d.codigoIATA, texto = d.localidad + " (" + d.codigoIATA + ")" }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudieron consultar los destinos del origen {Origen}.", origen);
                return Json(Array.Empty<object>());
            }
        }

        public IActionResult Privacy()
        {
            return View();
        }

        //******************** Acciones públicas para el NavBar sin autenticación ********************
        public IActionResult About()
        {
            return View();
        }

        public IActionResult Contact()
        {
            return View();
        }

        //******************** Conocer el rol del usuario actual (leído de la base de datos) ********************
        public async Task<IActionResult> VerRoles()
        {
            if (User.Identity?.IsAuthenticated != true)
            {
                return RedirectToAction("Index");
            }

            try
            {
                var user = await _userManager.GetUserAsync(User);
                if (user == null)
                {
                    ViewBag.Roles = new List<string>();
                    return View();
                }

                ViewBag.Roles = await _userManager.GetRolesAsync(user);
                ViewBag.NombreUsuario = user.UserName;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al consultar los roles del usuario actual.");
                TempData["Error"] = "No se pudo consultar la información de tu rol en este momento.";
                ViewBag.Roles = new List<string>();
            }

            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
