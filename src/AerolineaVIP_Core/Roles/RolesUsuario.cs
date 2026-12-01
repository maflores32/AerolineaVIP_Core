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

                // 2. Permisos predeterminados por rol. Se siembran la primera vez, y se vuelven a
                //    sembrar automáticamente si PermisosPredeterminados.VersionSiembra cambió (así una
                //    corrección de la matriz, como la de DP-13 sobre el rol Pasajero, llega también a
                //    una base de datos que ya tenía los permisos viejos, sin pasos manuales). Si el
                //    superusuario ya personalizó los permisos de un rol para esa misma versión, esta
                //    comprobación no los toca.
                foreach (var rolNombre in NombresRol.Todos.Where(r => r != NombresRol.SuperUsuario))
                {
                    var rol = await roleManager.FindByNameAsync(rolNombre);
                    if (rol == null) continue;

                    var claims = await roleManager.GetClaimsAsync(rol);
                    var marca = claims.FirstOrDefault(c => c.Type == PermisosPredeterminados.MarcaSiembra);
                    if (marca != null && marca.Value == PermisosPredeterminados.VersionSiembra) continue;

                    // Versión distinta (o nunca sembrado): se limpian los permisos y la marca anteriores
                    // y se vuelve a sembrar la matriz vigente desde cero.
                    foreach (var claimAnterior in claims.Where(c => c.Type == "Permission" || c.Type == PermisosPredeterminados.MarcaSiembra))
                    {
                        await roleManager.RemoveClaimAsync(rol, claimAnterior);
                    }

                    foreach (var permiso in PermisosPredeterminados.Para(rolNombre).Distinct())
                    {
                        await roleManager.AddClaimAsync(rol, new Claim("Permission", permiso));
                    }
                    await roleManager.AddClaimAsync(rol, new Claim(PermisosPredeterminados.MarcaSiembra, PermisosPredeterminados.VersionSiembra));
                }

                // 3. Usuarios iniciales (semilla) de los cuatro roles, creados por código.
                var users = new[]
                {
                    new { Id = (string?)null, Username = "Counter", Email = "counter@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Counter } },
                    new { Id = (string?)null, Username = "Administrador", Email = "admin@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Administrador } },
                    new { Id = (string?)null, Username = "SuperUsuario", Email = "superusuario@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.SuperUsuario } },
                    new { Id = (string?)null, Username = "Pasajero1", Email = "pasajero1@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Pasajero } },
                    new { Id = (string?)null, Username = "Pasajero2", Email = "pasajero2@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Pasajero } }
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
