# Sistema web de compra, reserva y administración de pasajes: Aerolínea VIP

**Universidad de las Fuerzas Armadas ESPE** · Ingeniería en Tecnologías de la Información
Desarrollo Web para Integración de Tecnologías · **Grupo 05**

## Integrantes
- Mateo Alexander Flores Hidalgo
- Rashell Estefany Pinos Cordero

## Descripción
Sistema web monolítico (ASP.NET Core MVC) para buscar vuelos, reservar, pagar (simulado), hacer
check-in y emitir comprobantes de una aerolínea con tres jets de 7 asientos.

- **SQL Server**: identidad (usuarios, roles y permisos como claims).
- **MongoDB**: datos operacionales (aeropuertos, rutas, aeronaves, vuelos, itinerarios, pasajeros,
  reservas, asignaciones, compras y datos del emisor).

## Tecnologías
ASP.NET Core 9.0 · MVC + Razor · Bootstrap · jQuery Unobtrusive Validation · ASP.NET Core Identity ·
SQL Server · MongoDB.Driver · Microsoft Account (OAuth 2.0) · async/await · XUnit

## Arquitectura
- Cada modelo tiene la **entidad** (`X.cs`) y la **clase parcial** (`X_Partial.cs`) con
  `[ModelMetadataType]`, Data Annotations y reglas de negocio.
- No se crean ViewModels propios; solo quedan los que vienen por defecto.
- No se usa serialización. Las sesiones guardan `UserId` y `UserName` con `SetString`, se eliminan al
  cerrar sesión y expiran tras 30 minutos de inactividad.

## Estructura
```
database/
  Core_AerolineaVipIdentity.sql   SQL Server: tablas de Identity
  Init_MongoDB_AerolineaVIP.js    MongoDB: colecciones, validadores e índices (sin datos)
docs/                             Documentación del grupo
src/
  AerolineaVIP_Core.slnx          Solución
  AerolineaVIP_Core/              Aplicación (Controllers, Models, Services, Roles, Views, Areas, Data)
pruebas/
  AerolineaVIP.Pruebas/           Pruebas XUnit
  Evidencias/                     Capturas de las pruebas
```

## Requisitos
.NET SDK 9 · SQL Server · MongoDB en `mongodb://localhost:27017` · `mongosh` o MongoDB Compass

## Cómo ejecutar

1. **SQL Server.** Ajustar `ConnectionStrings:DefaultConnection` en `appsettings.json` si la instancia
   no es `Server=.`. Las migraciones se aplican solas al iniciar.

2. **MongoDB.** Crear la estructura:
   ```
   mongosh --file database/Init_MongoDB_AerolineaVIP.js
   ```
   > **Atención:** el script **borra** la base `AerolineaVIP_MongoBD` antes de crearla.
   > No incluye datos: se necesitan los catálogos, aeropuertos, rutas, aeronaves y datos del emisor.

3. **Login con Microsoft.** Configurar las claves como secretos de usuario (no subirlas al repositorio):
   ```
   cd src/AerolineaVIP_Core
   dotnet user-secrets set "MicrosoftClientId" "<id de cliente>"
   dotnet user-secrets set "MicrosoftSecretId" "<valor del secreto>"
   ```

4. **Ejecutar** desde `src/AerolineaVIP_Core`:
   ```
   dotnet run --launch-profile https
   ```
   Abrir `https://localhost:7124`. Al iniciar se crean los roles, permisos y usuarios de prueba.

## Usuarios de prueba

| Usuario | Contraseña | Rol |
|---|---|---|
| `SuperUsuario` | `123` | Superusuario (`ROL-SUP`) |
| `Administrador` | `123` | Administrador (`ROL-ADM`) |
| `Counter` | `123` | Counter (`ROL-CNT`) |
| `Pasajero1` | `123` | Pasajero (`ROL-CLI`) |
| `Pasajero2` | `123` | Pasajero (`ROL-CLI`) |

El registro público solo permite crear cuentas de **Pasajero**. Los usuarios nuevos de Microsoft
también reciben ese rol.

## Flujo principal
1. **Buscar vuelos** (origen, destino, fecha y de 1 a 7 pasajeros).
2. Elegir **asientos** en el mapa de cabina.
3. Registrar los pasajeros y **reservar** (queda PENDIENTE por 24 horas).
4. **Pagar** (simulado; una tarjeta terminada en `0000` se rechaza).
5. **Mis viajes → Check-in** con el código de reserva (desde 24 h hasta 60 min antes).
6. **Mis viajes → Comprobantes**.

## Reglas principales
- Máximo 7 asientos por vuelo; un asiento no puede ocuparse dos veces.
- Un pasajero no se repite en un vuelo; un cliente no tiene dos reservas activas del mismo vuelo.
- Margen en tierra de 45 minutos (60 con Galápagos).
- Las reservas pendientes vencidas pasan a EXPIRADA al consultarse y liberan sus asientos.
- Cancelación de una reserva pagada: nota de crédito del 100 % (48 h o más antes) o del 80 %.
- Check-in solo para reservas confirmadas, calculado con la hora de Ecuador (UTC-5).
- IVA del 15 % incluido en el precio. Comprobantes académicos sin validez tributaria real.

## Roles y permisos
Los permisos son claims de rol (`Permission = Módulo.Acción`). El Superusuario tiene acceso total y
ajusta la matriz en **Administración → Permisos**.

## Pruebas
Con MongoDB en ejecución (las pruebas de flujo usan una base temporal):
```
dotnet test pruebas/AerolineaVIP.Pruebas
```
Resultado registrado: 25 de 25 pruebas aprobadas.

| Casos | Ejecución | Estado |
|---|---|---|
| CP-004, 005, 006, 009, 012, 013, 015, 017–021, 026–028 | XUnit | Aprobado |
| CP-001, 002, 003, 008, 010, 011 | Manual con captura | Aprobado |
| CP-031 | Manual (solo SQL Server) | Parcial |
| CP-007, 014, 016, 022, 023, 024, 025, 029, 030 | Manual | Aprobado |

CP-032 (auditoría) queda fuera del alcance.

## Limitaciones conocidas
- No se implementa la venta condicionada de tramos sueltos (DP-09).
- El panel permite consultar usuarios y editar sus roles, pero no crear ni eliminar cuentas.
- La confirmación del pago actualiza varias colecciones sin una transacción.
- Los respaldos no están automatizados.
- El reporte de ocupación filtra por fecha y estado del vuelo, no por ruta.

## Documentación
En `docs/` está el documento de decisiones pendientes (DP-01 a DP-15). Cambios posteriores: las
reservas pendientes ya expiran (DP-07) y el check-in usa la hora de Ecuador (DP-12).