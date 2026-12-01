# Sistema web de compra, reserva y administración de pasajes – Aerolínea VIP

**Universidad de las Fuerzas Armadas ESPE** · Ingeniería en Tecnologías de la Información
Desarrollo Web para Integración de Tecnologías · Segundo Parcial · **Grupo 05**

## Integrantes
- Mateo Alexander Flores Hidalgo
- Rashell Estefany Pinos Cordero

## Descripción
Sistema web monolítico (ASP.NET Core MVC) para la búsqueda, reserva, pago, check-in y
emisión de comprobantes de una aerolínea ejecutiva de tres jets (cabina de 7 asientos).
Separa dos bases de datos con responsabilidades distintas:

- **SQL Server** — exclusivamente identidad (ASP.NET Core Identity: usuarios, roles, claims de permiso).
- **MongoDB** — todos los datos operacionales: aeropuertos, rutas, aeronaves, vuelos, itinerarios,
  pasajeros, reservas, asignaciones de asiento, compras, pagos y comprobantes.

## Tecnologías
ASP.NET Core 9.0 · MVC + Razor · Bootstrap 5 · jQuery + jQuery Unobtrusive Validation ·
ASP.NET Core Identity · SQL Server (identidad) · MongoDB.Driver (datos operacionales) ·
Login federado con Microsoft Account (OAuth2 / OpenID Connect) · async/await en toda la
capa de datos y controladores.

## Arquitectura del modelo (sin ViewModels)
Por cada colección de MongoDB existen exactamente **dos clases**, siguiendo el criterio de
Validaciones Centralizadas:

- **Entidad** (`X.cs`): solo los campos que se guardan en Mongo, sin Data Annotations.
- **Parcial** (`X_Partial.cs`): `[ModelMetadataType]` + Data Annotations + toda la lógica
  de negocio (armado del documento, validaciones, cálculos), como métodos estáticos.

Los controladores solo orquestan: reciben la petición, llaman al método estático de la
clase parcial y traducen el resultado a una vista. Los datos que no corresponden a una
colección propia (filtros de búsqueda, KPIs del panel administrativo) **no** se modelan
como un tercer tipo de clase: viajan como parámetros sueltos de la acción, o se calculan
en una clase de `Services/` (agregación entre colecciones) y se entregan a la vista por
`ViewData`.

## Estructura de carpetas
```
database/                     Scripts de las dos bases de datos (no se modifican)
  Core_AerolineaVipIdentity.sql        SQL Server: tablas de Identity + datos iniciales
  01_Estructura_AerolineaVIP_Mongo.js  MongoDB: colecciones, índices y catálogos
  02_Datos_AerolineaVIP_Mongo.js       MongoDB: datos de ejemplo (vuelos, reservas, etc.)
docs/                          Documentación del grupo (decisiones pendientes, entregas)
src/AerolineaVIP_Core/
  Controllers/                 Un controlador por colección de Mongo + Admin/Home
  Models/                      Entidad + Parcial por colección (ver arquitectura arriba)
  Services/                    Agregaciones entre colecciones (ServicioReportes)
  Roles/                       Catálogo de roles y permisos (claims), siembra inicial
  Views/                       Vistas Razor, una carpeta por controlador
  Data/                        DbContext de SQL Server (Identity) y de MongoDB
```

## Cómo ejecutar el proyecto

1. **SQL Server (identidad)**
   - Ajuste la cadena `ConnectionStrings:DefaultConnection` en `appsettings.json` si su
     instancia de SQL Server no es la local por defecto (`Server=.`).
   - No es necesario correr `Core_AerolineaVipIdentity.sql` a mano para las tablas de
     Identity: el proyecto aplica las migraciones de Entity Framework automáticamente al
     iniciar (`Database.MigrateAsync()` en `Program.cs`).

2. **MongoDB (datos operacionales)**
   - Levante una instancia local de MongoDB (`mongodb://localhost:27017` por defecto,
     configurable en `appsettings.json` → `MongoDb:ConnectionString`).
   - Ejecute, en este orden, los dos scripts de `database/` con `mongosh`:
     ```
     mongosh < database/01_Estructura_AerolineaVIP_Mongo.js
     mongosh < database/02_Datos_AerolineaVIP_Mongo.js
     ```

3. **Login federado (Microsoft Account)**
   - El proyecto lee `MicrosoftClientId` y `MicrosoftSecretId` de la configuración
     (recomendado: `dotnet user-secrets` en desarrollo, nunca en `appsettings.json`
     versionado). Sin estas claves, el login normal con usuario y contraseña sigue
     funcionando con normalidad; solo el botón de Microsoft quedará inoperante.

4. **Ejecutar**
   - Abra la solución en Visual Studio (o `dotnet run` desde `src/AerolineaVIP_Core`).
   - Al iniciar, la aplicación crea automáticamente los 4 roles, sus permisos
     predeterminados y los usuarios semilla (ver tabla siguiente).

## Usuarios de prueba (creados por código al iniciar)

| Usuario        | Contraseña | Rol            | Notas                                                       |
|----------------|------------|----------------|--------------------------------------------------------------|
| `SuperUsuario` | `123`      | Superusuario   | Acceso irrestricto a todo el sistema.                        |
| `Administrador`| `123`      | Administrador  | CRUD operativo completo; gestión de roles; no gestiona claves ajenas a su alcance. |
| `Counter`      | `123`      | Counter        | Consulta, check-in asistido y gestión de reservas/pasajeros. |
| `Pasajero1`    | `123`      | Pasajero       | Ya tiene reservas de ejemplo cargadas (ver `database/02_...`), para probar "Mis reservas", pago y check-in sin capturar datos desde cero. |
| `Pasajero2`    | `123`      | Pasajero       | Igual que `Pasajero1`, con otro conjunto de reservas de ejemplo. |

También puede registrarse como nuevo pasajero o counter desde `/Identity/Account/Register`
(el registro público nunca permite elegir Administrador o Superusuario; esa restricción se
valida en el servidor).

## Roles y permisos (RBAC)
Los permisos se guardan como claims de rol (`"Permission" = "Módulo.Acción"`) y se siembran
una sola vez al iniciar; desde entonces el Superusuario puede ajustarlos en **Seguridad →
Permisos**. El Superusuario siempre tiene acceso irrestricto, sin pasar por la matriz de
permisos. Cada menú y cada botón de Crear/Editar/Eliminar en las vistas, y cada acción de
cada controlador, están protegidos con el mismo chequeo de permiso.

## Documentación del grupo
En `docs/` se encuentra la documentación de esta entrega: portada académica y la
evaluación de resultados de las Decisiones Pendientes (DP-01 a DP-15) del primer parcial.
