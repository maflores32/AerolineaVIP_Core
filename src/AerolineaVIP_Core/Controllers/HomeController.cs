using AerolineaVIP_Core.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace AerolineaVIP_Core.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly UserManager<IdentityUser> _userManager;

        public HomeController(ILogger<HomeController> logger, UserManager<IdentityUser> userManager)
        {
            _logger = logger;
            _userManager = userManager;
        }

        public IActionResult Index()
        {
            return View();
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
