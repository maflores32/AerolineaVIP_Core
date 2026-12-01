using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace AerolineaVIP_Core.Roles
{
    public class RolesUsuarios
    {
        /// <summary>
        /// Inicializa roles, permisos predeterminados y usuarios semilla en la base de datos de Identity.
        /// Debe ejecutarse DESPUÉS de aplicar las migraciones (las tablas deben existir).
        /// </summary>
        public static async Task InitializeRoles(IServiceProvider serviceProvider)
        {
            var logger = serviceProvider.GetService<ILogger<RolesUsuarios>>();
            try
            {
                // Resolución de servicios para gestionar roles y usuarios
                var roleManager = serviceProvider.GetRequiredService<RoleManager<IdentityRole>>();
                var userManager = serviceProvider.GetRequiredService<UserManager<IdentityUser>>();

                // 1. Roles de la Aerolínea VIP
                foreach (var role in NombresRol.Todos)
                {
                    if (!await roleManager.RoleExistsAsync(role))
                    {
                        await roleManager.CreateAsync(new IdentityRole(role));
                    }
                }

                // 2. Permisos predeterminados por rol (se siembran una sola vez; luego los edita el superusuario)
                foreach (var rolNombre in NombresRol.Todos.Where(r => r != NombresRol.SuperUsuario))
                {
                    var rol = await roleManager.FindByNameAsync(rolNombre);
                    if (rol == null) continue;

                    var claims = await roleManager.GetClaimsAsync(rol);
                    if (claims.Any(c => c.Type == PermisosPredeterminados.MarcaSiembra)) continue;

                    foreach (var permiso in PermisosPredeterminados.Para(rolNombre).Distinct())
                    {
                        await roleManager.AddClaimAsync(rol, new Claim("Permission", permiso));
                    }
                    await roleManager.AddClaimAsync(rol, new Claim(PermisosPredeterminados.MarcaSiembra, PermisosPredeterminados.VersionSiembra));
                }

                // 3. Usuarios iniciales (semilla) de los cuatro roles, creados por código.
                //    Los dos pasajeros usan el mismo Id que ya traen las reservas semilla del script
                //    02 de Mongo (RV00000001/06/11 y RV00000002/07/12), para poder iniciar sesión y
                //    probar "Mis reservas", pago y check-in con datos ya cargados.
                var users = new[]
                {
                    new { Id = (string?)null, Username = "Counter", Email = "counter@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Counter } },
                    new { Id = (string?)null, Username = "Administrador", Email = "admin@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Administrador } },
                    new { Id = (string?)null, Username = "SuperUsuario", Email = "superusuario@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.SuperUsuario } },
                    new { Id = (string?)"7c1e4a20-0001-4b6e-9a01-000000000001", Username = "Pasajero1", Email = "pasajero1@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Pasajero } },
                    new { Id = (string?)"7c1e4a20-0002-4b6e-9a01-000000000002", Username = "Pasajero2", Email = "pasajero2@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Pasajero } }
                };

                foreach (var userInfo in users)
                {
                    var user = await userManager.FindByNameAsync(userInfo.Username);
                    if (user == null)
                    {
                        user = userInfo.Id == null
                            ? new IdentityUser { UserName = userInfo.Username, Email = userInfo.Email, EmailConfirmed = true }
                            : new IdentityUser { Id = userInfo.Id, UserName = userInfo.Username, Email = userInfo.Email, EmailConfirmed = true };
                        var result = await userManager.CreateAsync(user, userInfo.Password);
                        if (result.Succeeded)
                        {
                            foreach (var role in userInfo.Roles)
                                await userManager.AddToRoleAsync(user, role);
                        }
                        else
                        {
                            logger?.LogWarning("No se pudo crear el usuario semilla {User}: {Errores}", userInfo.Username,
                                string.Join("; ", result.Errors.Select(e => e.Description)));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error al inicializar roles y usuarios semilla.");
            }
        }
    }
}
