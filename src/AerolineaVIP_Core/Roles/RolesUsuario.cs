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

                // 3. Usuarios iniciales (semilla): superusuario, administrador y counter creados por código
                var users = new[]
                {
                    new { Username = "Counter", Email = "counter@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Counter } },
                    new { Username = "Administrador", Email = "admin@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.Administrador } },
                    new { Username = "SuperUsuario", Email = "superusuario@aerolineavip.com", Password = "123", Roles = new[] { NombresRol.SuperUsuario } }
                };

                foreach (var userInfo in users)
                {
                    var user = await userManager.FindByNameAsync(userInfo.Username);
                    if (user == null)
                    {
                        user = new IdentityUser { UserName = userInfo.Username, Email = userInfo.Email, EmailConfirmed = true };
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

                // 4. Pasajero demo con el Id fijo de las reservas R01, R06 y R11 del script 02 de Mongo
                //    (así "Mis reservas" muestra datos). Solo escribe en Identity; no toca los scripts.
                const string idPasajeroDemo = "7c1e4a20-0001-4b6e-9a01-000000000001";
                if (await userManager.FindByIdAsync(idPasajeroDemo) == null && await userManager.FindByNameAsync("repinos1") == null)
                {
                    var demo = new IdentityUser { Id = idPasajeroDemo, UserName = "repinos1", Email = "repinos1@gmail.com", EmailConfirmed = true };
                    var resultadoDemo = await userManager.CreateAsync(demo, "123");
                    if (resultadoDemo.Succeeded)
                        await userManager.AddToRoleAsync(demo, NombresRol.Pasajero);
                    else
                        logger?.LogWarning("No se pudo crear el pasajero demo: {Errores}", string.Join("; ", resultadoDemo.Errors.Select(e => e.Description)));
                }
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error al inicializar roles y usuarios semilla.");
            }
        }
    }
}
