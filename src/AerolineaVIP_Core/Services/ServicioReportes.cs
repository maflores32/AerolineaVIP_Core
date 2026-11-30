using System.Globalization;
using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Services
{
    // Calcula los indicadores del panel del administrador (MOD-12, pantalla 17) y del
    // reporte de ocupación y ventas (pantalla 21).
    // No es un Model: no representa ninguna colección de MongoDB ni se guarda en ningún
    // lado, así que no se modela como Entidad+Parcial (eso sería un ViewModel disfrazado).
    // Es un Service, igual que ServicioPermisos: el controlador solo lo invoca.
    public class ServicioReportes
    {
        public const int MaximoVuelosListados = 100;

        private readonly AerolineaMongoContext _db;

        public ServicioReportes(AerolineaMongoContext db)
        {
            _db = db;
        }

        // Única regla de este cálculo: el rango de fechas debe ser coherente
        public static string? ValidarRango(DateTime? desde, DateTime? hasta)
        {
            if (desde.HasValue && hasta.HasValue && hasta.Value.Date < desde.Value.Date)
                return "La fecha final no puede ser anterior a la inicial.";
            return null;
        }

        public static string Moneda(decimal valor) => "$ " + valor.ToString("N2", CultureInfo.InvariantCulture);

        public static string Rango(DateTime? desde, DateTime? hasta) => desde == null || hasta == null
            ? "Todas las fechas"
            : desde.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) + " al "
              + hasta.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        // Lee MongoDB y calcula los indicadores, el listado de vuelos y los estados del desplegable
        public async Task<(
            int VuelosHoy,
            int ReservasPendientes,
            int AeronavesDisponibles,
            int RutasActivas,
            decimal IngresosMes,
            decimal IngresosEstimados,
            int AsientosComercializados,
            int PorcentajeOcupacionPromedio,
            List<Vuelo> Vuelos,
            List<Catalogo> EstadosVuelo)> CalcularAsync(DateTime? desde, DateTime? hasta, string? estado)
        {
            var hoy = Vuelo.HoyUtc();
            var inicioMes = new DateTime(hoy.Year, hoy.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var estadosVuelo = await _db.Catalogos
                .Find(c => c.tipo == "EstadoVuelo")
                .SortBy(c => c.descripcion)
                .ToListAsync();

            var vuelosHoy = (int)await _db.Vuelos.CountDocumentsAsync(v => v.fechaOperacion >= hoy && v.fechaOperacion < hoy.AddDays(1));
            var reservasPendientes = (int)await _db.Reservas.CountDocumentsAsync(r => r.estado == "PENDIENTE");
            var aeronavesDisponibles = (int)await _db.Aeronaves.CountDocumentsAsync(a => a.estado == "DISPONIBLE");
            var rutasActivas = (int)await _db.Rutas.CountDocumentsAsync(r => r.activa);

            // Ingresos del mes: solo las compras pagadas
            var importes = await _db.Compras
                .Find(c => c.estado == "PAGADA" && c.fechaCompra >= inicioMes)
                .Project(c => c.importe)
                .ToListAsync();
            var ingresosMes = importes.Sum();

            var fb = Builders<Vuelo>.Filter;
            var condiciones = new List<FilterDefinition<Vuelo>>();

            if (desde.HasValue)
                condiciones.Add(fb.Gte(v => v.fechaOperacion, DateTime.SpecifyKind(desde.Value.Date, DateTimeKind.Utc)));

            if (hasta.HasValue)
                condiciones.Add(fb.Lt(v => v.fechaOperacion, DateTime.SpecifyKind(hasta.Value.Date, DateTimeKind.Utc).AddDays(1)));

            if (!string.IsNullOrWhiteSpace(estado))
                condiciones.Add(fb.Eq(v => v.estado, estado));

            var filtroVuelos = condiciones.Count == 0 ? fb.Empty : fb.And(condiciones);

            var vuelos = await _db.Vuelos
                .Find(filtroVuelos)
                .SortBy(v => v.fechaOperacion).ThenBy(v => v.frecuencia.horaSalida)
                .Limit(MaximoVuelosListados)
                .ToListAsync();

            await Vuelo.CargarOcupacionAsync(_db, vuelos);

            var ingresosEstimados = vuelos.Sum(v => v.IngresosEstimados);
            var asientosComercializados = vuelos.Sum(v => v.AsientosOcupados);
            var porcentajeOcupacionPromedio = vuelos.Count == 0
                ? 0
                : (int)Math.Round(vuelos.Average(v => v.PorcentajeOcupacion));

            return (vuelosHoy, reservasPendientes, aeronavesDisponibles, rutasActivas, ingresosMes,
                ingresosEstimados, asientosComercializados, porcentajeOcupacionPromedio, vuelos, estadosVuelo);
        }
    }
}
