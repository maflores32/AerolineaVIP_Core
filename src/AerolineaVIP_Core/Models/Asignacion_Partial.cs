using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using AerolineaVIP_Core.Data;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de Asignacion: validaciones (AsignacionMetadata) y la lógica de negocio
    // del check-in (pantalla 15) y de los cambios de estado que piden Reserva y Compra
    // cuando confirman o cancelan sus asignaciones.
    [ModelMetadataType(typeof(AsignacionMetadata))]
    public partial class Asignacion
    {
        // Estados de una asignación (catálogo EstadoAsignacion)
        public const string EstadoPendiente = "PENDIENTE";
        public const string EstadoConfirmada = "CONFIRMADA";
        public const string EstadoCancelada = "CANCELADA";
        public const string EstadoLiberada = "LIBERADA";

        // Estados del check-in embebido (catálogo EstadoCheckIn)
        public const string EstadoCheckInCompletado = "COMPLETADO";
        public const string EstadoCheckInAnulado = "ANULADO";

        [BsonIgnore] public string ImporteTexto => "$ " + importeTramo.ToString("N2", CultureInfo.InvariantCulture);
        [BsonIgnore] public string FechaTexto => fechaAsignacion.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        [BsonIgnore] public bool TieneCheckIn => checkIn?.estado == EstadoCheckInCompletado;

        [BsonIgnore] public string ClaseEstado => estado switch
        {
            EstadoConfirmada => "bg-danger",   // asiento ocupado: rojo, igual que en la cabina
            EstadoPendiente => "text-bg-secondary",
            _ => "bg-secondary"
        };

        // RF-050: un asiento solo puede tener una asignación activa por vuelo
        public static async Task CrearIndiceAsientoUnicoAsync(AerolineaMongoContext db)
        {
            var claves = Builders<Asignacion>.IndexKeys.Ascending(a => a.vueloId).Ascending(a => a.numeroAsiento);
            var opciones = new CreateIndexOptions<Asignacion>
            {
                Name = "ux_asiento_activo",
                Unique = true,
                PartialFilterExpression = Builders<Asignacion>.Filter.In(a => a.estado, new[] { EstadoPendiente, EstadoConfirmada })
            };
            await db.Asignaciones.Indexes.CreateOneAsync(new CreateIndexModel<Asignacion>(claves, opciones));
        }

        // ---------- LÓGICA DE NEGOCIO: CONSULTA POR RESERVA ----------

        public static async Task<List<Asignacion>> DeReservaAsync(AerolineaMongoContext db, string reservaId) =>
            await db.Asignaciones.Find(a => a.reservaId == reservaId).SortBy(a => a.numeroAsiento).ToListAsync();

        // Total a pagar: suma de los tramos de las asignaciones
        public static decimal CalcularTotal(IEnumerable<Asignacion> asignaciones) =>
            asignaciones.Sum(a => a.importeTramo);

        // ---------- LÓGICA DE NEGOCIO: CONFIRMACIÓN DE PAGO (la invoca Compra) ----------

        // Pasa a CONFIRMADA todas las asignaciones PENDIENTES de una reserva ya pagada
        public static async Task ConfirmarPorReservaAsync(AerolineaMongoContext db, string reservaId)
        {
            await db.Asignaciones.UpdateManyAsync(
                Builders<Asignacion>.Filter.Eq(a => a.reservaId, reservaId) & Builders<Asignacion>.Filter.Eq(a => a.estado, EstadoPendiente),
                Builders<Asignacion>.Update.Set(a => a.estado, EstadoConfirmada));
        }

        public static string? ValidarReservaParaCheckIn(Reserva reserva) =>
            reserva.estado == Reserva.EstadoConfirmada
                ? null
                : "El check-in solo está disponible para reservas CONFIRMADAS (con la compra ya pagada).";

        // ---------- LÓGICA DE NEGOCIO: CHECK-IN (pantalla 15) ----------

        // DP-12: antes esta ventana solo comparaba fechas (abierta todo el día del vuelo, incluso
        // después de la hora de salida). Ahora se calcula la hora exacta de salida del vuelo y se exige
        // la política original: el check-in abre 24 horas antes de esa hora y cierra 60 minutos antes.
        public static bool VentanaCheckInAbierta(Vuelo vuelo)
        {
            if (!Vuelo.EstadosVendibles.Contains(vuelo.estado)) return false;

            var salida = vuelo.SalidaProgramada();
            var ahora = Vuelo.AhoraEcuador();

            return ahora >= salida.AddHours(-24) && ahora <= salida.AddMinutes(-60);
        }

        // Registra el check-in de una asignación. Solo procede sobre asientos CONFIRMADOS
        // (es decir, con la compra ya pagada) que todavía no tengan check-in completado.
        public static async Task<List<ValidationResult>> RegistrarCheckInAsync(AerolineaMongoContext db, string asignacionId, Vuelo vuelo)
        {
            var errores = new List<ValidationResult>();

            var asignacion = await db.Asignaciones.Find(a => a._id == asignacionId).FirstOrDefaultAsync();
            if (asignacion == null)
            {
                errores.Add(new ValidationResult("La asignación no existe.", new[] { string.Empty }));
                return errores;
            }
            if (asignacion.estado != EstadoConfirmada)
            {
                errores.Add(new ValidationResult("Solo se puede hacer check-in de asientos confirmados (compra pagada).", new[] { string.Empty }));
                return errores;
            }
            if (asignacion.TieneCheckIn)
            {
                errores.Add(new ValidationResult("Este pasajero ya completó el check-in.", new[] { string.Empty }));
                return errores;
            }
            if (!VentanaCheckInAbierta(vuelo))
            {
                errores.Add(new ValidationResult("El check-in no está disponible para este vuelo.", new[] { string.Empty }));
                return errores;
            }

            var idSqlCheckIn = await SiguienteIdSqlCheckInAsync(db);
            var checkIn = new CheckInAsignacion
            {
                idSql = idSqlCheckIn,
                fechaRegistro = DateTime.UtcNow,
                estado = EstadoCheckInCompletado
            };

            await db.Asignaciones.UpdateOneAsync(
                Builders<Asignacion>.Filter.Eq(a => a._id, asignacionId),
                Builders<Asignacion>.Update.Set(a => a.checkIn, checkIn));

            return errores;
        }

        // El check-in embebido tiene su propio idSql (no es el mismo contador que Asignacion.idSql);
        // Mongo no tiene autoincremento, así que se calcula como el mayor existente + 1.
        private static async Task<int> SiguienteIdSqlCheckInAsync(AerolineaMongoContext db)
        {
            var existentes = await db.Asignaciones
                .Find(a => a.checkIn != null)
                .Project(a => a.checkIn!.idSql)
                .ToListAsync();

            return existentes.Count == 0 ? 1 : existentes.Max() + 1;
        }
    }

    public class AsignacionMetadata
    {
        [Display(Name = "Reserva")]
        [Required(ErrorMessage = "La reserva es obligatoria.")]
        public string reservaId { get; set; } = default!;

        [Display(Name = "Pasajero")]
        [Required(ErrorMessage = "El pasajero es obligatorio.")]
        public string pasajeroId { get; set; } = default!;

        [Display(Name = "Vuelo")]
        [Required(ErrorMessage = "El vuelo es obligatorio.")]
        public string vueloId { get; set; } = default!;

        [Display(Name = "Asiento")]
        [Range(1, 500, ErrorMessage = "El número de asiento debe estar entre {1} y {2}.")]
        public int numeroAsiento { get; set; }

        [Display(Name = "Importe del tramo (USD)")]
        [Range(typeof(decimal), "0.01", "10000", ErrorMessage = "El importe debe estar entre {1} y {2}.")]
        [DataType(DataType.Currency)]
        public decimal importeTramo { get; set; }

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        public string estado { get; set; } = default!;

        [Display(Name = "Fecha de asignación")]
        [DataType(DataType.DateTime)]
        public DateTime fechaAsignacion { get; set; }
    }
}
