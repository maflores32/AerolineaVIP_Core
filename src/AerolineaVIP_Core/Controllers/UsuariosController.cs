using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AerolineaVIP_Core.Controllers
{
    // MOD-01 / RF-043: administración de cuentas. Exige sesión y el permiso Usuarios.<acción> (Administrador y SuperUsuario)
    [Authorize]
    public class UsuariosController : Controller
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ServicioPermisos _servicioPermisos; 
        private readonly ILogger<UsuariosController> _logger;

        // Roles que SOLO el superusuario puede asignar o revocar (el administrador no puede escalar privilegios)
        private static readonly string[] RolesReservadosSuper = { NombresRol.SuperUsuario, NombresRol.Administrador };

        public UsuariosController(UserManager<IdentityUser> userManager, RoleManager<IdentityRole> roleManager, ServicioPermisos servicioPermisos, ILogger<UsuariosController> logger)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _servicioPermisos = servicioPermisos;
            _logger = logger;
        }

        // Muestra la lista de usuarios registrados y pasa sus roles mediante ViewBag
        [AutorizarPermiso(ModulosPermiso.Usuarios, AccionesPermiso.Ver)]
        public async Task<IActionResult> Index()
        {
            try
            {
                var usuarios = await _userManager.Users.ToListAsync();
                var rolesPorUsuario = new Dictionary<string, IList<string>>();

                foreach (var user in usuarios)
                {
                    rolesPorUsuario[user.Id] = await _userManager.GetRolesAsync(user);
                }

                ViewBag.RolesPorUsuario = rolesPorUsuario;
                return View(usuarios);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar la lista de usuarios y roles.");
                TempData["Error"] = "No se pudo cargar la lista de usuarios. Intente nuevamente.";
                ViewBag.RolesPorUsuario = new Dictionary<string, IList<string>>();
                return View(new List<IdentityUser>());
            }
        }

        [AutorizarPermiso(ModulosPermiso.Usuarios, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> EditarRoles(string usuarioId)
        {
            if (string.IsNullOrEmpty(usuarioId)) return NotFound();

            try
            {
                var user = await _userManager.FindByIdAsync(usuarioId);
                if (user == null) return NotFound();

                var rolesDelObjetivo = await _userManager.GetRolesAsync(user);
                if (!User.IsInRole(NombresRol.SuperUsuario) && rolesDelObjetivo.Any(r => RolesReservadosSuper.Contains(r)))
                {
                    TempData["Error"] = "Solo el SuperUsuario puede modificar a un Administrador o SuperUsuario.";
                    return RedirectToAction(nameof(Index));
                }

                var disponibles = await _roleManager.Roles.Select(r => r.Name!).ToListAsync();
                // El administrador no ve (ni puede asignar) los roles reservados al superusuario
                if (!User.IsInRole(NombresRol.SuperUsuario))
                    disponibles = disponibles.Where(r => !RolesReservadosSuper.Contains(r)).ToList();
                ViewBag.RolesDisponibles = disponibles;
                ViewBag.RolesAsignados = await _userManager.GetRolesAsync(user);

                return View(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar los roles del usuario {UsuarioId}.", usuarioId);
                TempData["Error"] = "No se pudieron cargar los roles del usuario seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(ModulosPermiso.Usuarios, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> EditarRoles(string usuarioId, string[] rolesSeleccionados)
        {
            if (string.IsNullOrEmpty(usuarioId)) return NotFound();

            try
            {
                var user = await _userManager.FindByIdAsync(usuarioId);
                if (user == null) return NotFound();

                rolesSeleccionados ??= Array.Empty<string>();
                var seleccion = rolesSeleccionados.Distinct().ToList();
                var rolesActuales = await _userManager.GetRolesAsync(user);
                var actorEsSuper = User.IsInRole(NombresRol.SuperUsuario);

                // Los roles enviados deben existir (se valida en el servidor)
                foreach (var nombre in seleccion)
                {
                    if (!await _roleManager.RoleExistsAsync(nombre))
                        return await RechazarAsync(user, "El rol seleccionado no existe.", $"Rol inexistente: {nombre}");
                }

                // =========================================================================
                // REGLA DE NEGOCIO RN-R03: Un usuario no puede modificarse sus propios roles
                // =========================================================================
                var usuarioActualId = _userManager.GetUserId(User);
                if (user.Id == usuarioActualId)
                    return await RechazarAsync(user, "Por seguridad (RN-R03), no puedes modificar tus propios roles.", "Intento de autoasignación de roles (RN-R03)");

                // Seguridad: solo el superusuario toca los roles ROL-SUP / ROL-ADM (evita escalar privilegios)
                if (!actorEsSuper)
                {
                    if (rolesActuales.Any(r => RolesReservadosSuper.Contains(r)))
                        return await RechazarAsync(user, "Solo el SuperUsuario puede modificar a un Administrador o SuperUsuario.", "Intento de modificar un usuario privilegiado sin ser superusuario");
                    if (seleccion.Any(r => RolesReservadosSuper.Contains(r)))
                        return await RechazarAsync(user, "Solo el SuperUsuario puede asignar los roles Administrador o SuperUsuario.", "Intento de asignar un rol privilegiado sin ser superusuario");
                }

                // =========================================================================
                // REGLA DE NEGOCIO RN-R02: todo usuario debe conservar al menos un rol
                // =========================================================================
                if (!seleccion.Any())
                    return await RechazarAsync(user, "El usuario debe tener al menos un rol (RN-R02).", "Intento de dejar al usuario sin roles (RN-R02)");

                // =========================================================================
                // REGLA DE NEGOCIO RN-R04: Proteger al último administrador
                // =========================================================================
                bool eraAdmin = rolesActuales.Contains(NombresRol.Administrador);
                bool seguiraSiendoAdmin = seleccion.Contains(NombresRol.Administrador);
                if (eraAdmin && !seguiraSiendoAdmin)
                {
                    var admins = await _userManager.GetUsersInRoleAsync(NombresRol.Administrador);
                    if (admins.Count == 1 && admins[0].Id == user.Id)
                        return await RechazarAsync(user, "Por seguridad (RN-R04), no puedes eliminar el rol del último Administrador activo.", "Intento de quitar el último administrador (RN-R04)");
                }

                // Solo se aplican las diferencias (así el usuario nunca queda momentáneamente sin roles)
                var aQuitar = rolesActuales.Except(seleccion).ToList();
                var aAgregar = seleccion.Except(rolesActuales).ToList();

                if (aAgregar.Any())
                {
                    var addResult = await _userManager.AddToRolesAsync(user, aAgregar);
                    if (!addResult.Succeeded)
                        return await RechazarAsync(user, "No se pudieron asignar algunos roles al usuario.", "Error de Identity al asignar roles: " + string.Join("; ", addResult.Errors.Select(e => e.Code)));
                }
                if (aQuitar.Any())
                {
                    var removeResult = await _userManager.RemoveFromRolesAsync(user, aQuitar);
                    if (!removeResult.Succeeded)
                        return await RechazarAsync(user, "No se pudieron remover algunos roles del usuario.", "Error de Identity al quitar roles: " + string.Join("; ", removeResult.Errors.Select(e => e.Code)));
                }

                // Sincronizamos los Claims (Permisos) del rol al usuario
                foreach (var rol in seleccion)
                {
                    await _servicioPermisos.AsignarPermisosPredeterminadosAUsuario(user.Id, rol);
                }

                // Actualiza la estampa de seguridad para que el cambio de rol surta efecto (RN-R06)
                await _userManager.UpdateSecurityStampAsync(user);

                TempData["Exito"] = "Roles actualizados correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al actualizar los roles del usuario {UsuarioId}.", usuarioId);
                TempData["Error"] = "Ocurrió un error inesperado al actualizar los roles del usuario.";
                return RedirectToAction(nameof(Index));
            }
        }

        // Rechaza el cambio: avisa al usuario y deja constancia del intento en el log de la aplicación
        private Task<IActionResult> RechazarAsync(IdentityUser objetivo, string mensajeUsuario, string motivo)
        {
            _logger.LogWarning("Cambio de roles rechazado para {Usuario}: {Motivo}", objetivo.UserName, motivo);
            TempData["Error"] = mensajeUsuario;
            return Task.FromResult<IActionResult>(RedirectToAction(nameof(Index)));
        }
    }
}
