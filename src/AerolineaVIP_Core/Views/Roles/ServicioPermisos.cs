//******************** Servicio de Verificación de Permisos ********************
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using System.Security.Claims;

namespace AerolineaVIP_Core.Roles
{
    // Servicio SCOPED: los permisos de un usuario se consultan una sola vez por solicitud
    // (el menú y las vistas lo llaman varias veces y no deben repetir consultas a SQL Server).
    public class ServicioPermisos
    {
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ILogger<ServicioPermisos> _logger;

        private string? _usuarioEnCache;
        private HashSet<string>? _permisosEnCache;

        public ServicioPermisos(UserManager<IdentityUser> userManager, RoleManager<IdentityRole> roleManager, ILogger<ServicioPermisos> logger)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _logger = logger;
        }

        // ¿El usuario autenticado tiene el permiso "modulo.accion" en alguno de sus roles?
        public async Task<bool> TienePermisoAsync(ClaimsPrincipal user, string modulo, string accion)
        {
            if (user == null || user.Identity?.IsAuthenticated != true) return false;
            if (string.IsNullOrWhiteSpace(modulo) || string.IsNullOrWhiteSpace(accion)) return false;

            // El SuperUsuario (ROL-SUP) cuenta con acceso irrestricto a todo el sistema
            if (user.IsInRole(NombresRol.SuperUsuario)) return true;

            try
            {
                var permisos = await ObtenerPermisosAsync(user);
                return permisos.Contains($"{modulo}.{accion}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al verificar el permiso {Modulo}.{Accion} para el usuario {User}.", modulo, accion, user.Identity?.Name);
                // Ante un fallo de consulta se deniega el acceso por seguridad
                return false;
            }
        }

        // ¿Tiene al menos un permiso de "Ver" en alguno de los módulos indicados? (para mostrar menús)
        public async Task<bool> TieneAlgunoAsync(ClaimsPrincipal user, params string[] modulos)
        {
            foreach (var modulo in modulos)
                if (await TienePermisoAsync(user, modulo, AccionesPermiso.Ver)) return true;
            return false;
        }

        private async Task<HashSet<string>> ObtenerPermisosAsync(ClaimsPrincipal user)
        {
            var userId = _userManager.GetUserId(user);
            if (userId == null) return new HashSet<string>();

            if (_permisosEnCache != null && _usuarioEnCache == userId) return _permisosEnCache;

            var permisos = new HashSet<string>();
            var usuario = await _userManager.FindByIdAsync(userId);
            if (usuario != null)
            {
                foreach (var rolNombre in await _userManager.GetRolesAsync(usuario))
                {
                    var rol = await _roleManager.FindByNameAsync(rolNombre);
                    if (rol == null) continue;
                    // Permisos guardados en la tabla AspNetRoleClaims
                    foreach (var claim in await _roleManager.GetClaimsAsync(rol))
                        if (claim.Type == "Permission") permisos.Add(claim.Value);
                }
            }

            _usuarioEnCache = userId;
            _permisosEnCache = permisos;
            return permisos;
        }

        // Asigna y sincroniza los permisos de un rol a un usuario copiando los claims correspondientes
        public async Task AsignarPermisosPredeterminadosAUsuario(string userId, string roleName)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) return;

            var role = await _roleManager.FindByNameAsync(roleName);
            if (role == null) return;

            // Obtener los claims directos del rol
            var roleClaims = await _roleManager.GetClaimsAsync(role);
            var permisosDelRol = roleClaims.Where(c => c.Type == "Permission").ToList();

            if (!permisosDelRol.Any()) return;

            // Limpiar permisos anteriores del usuario para evitar duplicados
            var userClaims = await _userManager.GetClaimsAsync(user);
            foreach (var claim in userClaims.Where(c => c.Type == "Permission"))
            {
                await _userManager.RemoveClaimAsync(user, claim);
            }

            // Copiar los nuevos permisos al usuario
            foreach (var claim in permisosDelRol)
            {
                await _userManager.AddClaimAsync(user, new Claim("Permission", claim.Value));
            }
        }
    }
}
//******************************************************************************
