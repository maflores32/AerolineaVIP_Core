//******************** Catálogo de roles, módulos y permisos del sistema ********************
namespace AerolineaVIP_Core.Roles
{
    // Nombres de los roles del sistema (se usan en [Authorize(Roles = ...)] y en el menú)
    public static class NombresRol
    {
        public const string Pasajero = "ROL-CLI";       // Cliente / Pasajero
        public const string Counter = "ROL-CNT";        // Empleado de counter
        public const string Administrador = "ROL-ADM";  // Administrador
        public const string SuperUsuario = "ROL-SUP";   // Superusuario (gestión de roles y permisos, acceso total)

        public static readonly string[] Todos = { Pasajero, Counter, Administrador, SuperUsuario };

        // Roles que un visitante puede elegir al registrarse. Los privilegiados (ADM, SUP, CNT)
        // se asignan SOLO por código o por el superusuario / administrador (seguridad del registro).
        public static readonly string[] AutoRegistro = { Pasajero };

        public static string Descripcion(string rol) => rol switch
        {
            Pasajero => "Pasajero",
            Counter => "Counter",
            Administrador => "Administrador",
            SuperUsuario => "Superusuario",
            _ => rol
        };
    }

    public static class AccionesPermiso
    {
        public const string Ver = "Ver";
        public const string Crear = "Crear";
        public const string Actualizar = "Actualizar";
        public const string Eliminar = "Eliminar";

        public static readonly string[] Todas = { Ver, Crear, Actualizar, Eliminar };
    }

    // Módulos sobre los que se configuran permisos (clave usada en [AutorizarPermiso("Clave", "Accion")])
    public static class ModulosPermiso
    {
        public const string Aeropuertos = "Aeropuertos";
        public const string Rutas = "Rutas";
        public const string Aeronaves = "Aeronaves";
        public const string Vuelos = "Vuelos";
        public const string Itinerarios = "Itinerarios";
        public const string Pasajeros = "Pasajeros";
        public const string Reservas = "Reservas";
        public const string Compras = "Compras";
        public const string CheckIn = "CheckIn";
        public const string Comprobantes = "Comprobantes";
        public const string Usuarios = "Usuarios";
        public const string Reportes = "Reportes";

        public static readonly (string Clave, string Nombre)[] Todos =
        {
            (Aeropuertos, "Aeropuertos"),
            (Rutas, "Rutas y frecuencias"),
            (Aeronaves, "Aeronaves"),
            (Vuelos, "Vuelos"),
            (Itinerarios, "Itinerarios"),
            (Pasajeros, "Pasajeros"),
            (Reservas, "Reservas"),
            (Compras, "Compras / Pagos"),
            (CheckIn, "Check-in"),
            (Comprobantes, "Comprobantes"),
            (Usuarios, "Usuarios"),
            (Reportes, "Reportes")
        };
    }

    // Permisos predeterminados por rol (matriz del documento de Gestión de Roles, §4).
    // Se siembran una sola vez; luego el superusuario los ajusta desde Gestión de Permisos.
    public static class PermisosPredeterminados
    {
        public const string MarcaSiembra = "PermissionSeed";
        // v3: corrige la matriz de Pasajero (ver PermisosPredeterminados.Para). Subir este número
        // cuando la matriz cambie hace que RolesUsuarios.InitializeRoles vuelva a sembrar los
        // permisos predeterminados de ese rol la próxima vez que arranque la aplicación.
        public const string VersionSiembra = "v3";

        public static IEnumerable<string> Para(string rol)
        {
            static IEnumerable<string> Mod(string m, params string[] acciones) => acciones.Select(a => $"{m}.{a}");
            var V = AccionesPermiso.Ver; var C = AccionesPermiso.Crear;
            var A = AccionesPermiso.Actualizar; var E = AccionesPermiso.Eliminar;

            switch (rol)
            {
                case NombresRol.Administrador:
                    // MOD-02..MOD-10, MOD-12: CRUD completo; usuarios: consultar y administrar cuentas (RF-043)
                    return ModulosPermiso.Todos.Select(m => m.Clave)
                        .Where(m => m != ModulosPermiso.Usuarios)
                        .SelectMany(m => Mod(m, AccionesPermiso.Todas))
                        .Concat(Mod(ModulosPermiso.Usuarios, V, A));

                case NombresRol.Counter:
                    // MOD-09: consulta y asistencia; no crea vuelos/rutas/aeronaves ni gestiona usuarios/roles
                    return Mod(ModulosPermiso.Vuelos, V)
                        .Concat(Mod(ModulosPermiso.Itinerarios, V))
                        .Concat(Mod(ModulosPermiso.Pasajeros, V, C, A))
                        .Concat(Mod(ModulosPermiso.Reservas, V, C, A))
                        .Concat(Mod(ModulosPermiso.Compras, V))
                        .Concat(Mod(ModulosPermiso.CheckIn, V, C))
                        .Concat(Mod(ModulosPermiso.Comprobantes, V, C));

                case NombresRol.Pasajero:
                    return Mod(ModulosPermiso.Vuelos, V)
                        .Concat(Mod(ModulosPermiso.Reservas, V, C, A))
                        .Concat(Mod(ModulosPermiso.Compras, V, C))
                        .Concat(Mod(ModulosPermiso.CheckIn, V, C))
                        .Concat(Mod(ModulosPermiso.Comprobantes, V))
                        .Concat(Mod(ModulosPermiso.Itinerarios, V));

                default:
                    return Enumerable.Empty<string>();
            }
        }
    }
}
//*****************************************************************************************
