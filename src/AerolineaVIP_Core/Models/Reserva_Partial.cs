using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using AerolineaVIP_Core.Data;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de Reserva: validaciones (ReservaMetadata) y la lógica de negocio del
    // proceso de reserva (pantallas 8 a 10: selección de asiento, registro de pasajero y
    // creación de la reserva) y de su gestión y cancelación (pantallas 13 y 14).
    [ModelMetadataType(typeof(ReservaMetadata))]
    public partial class Reserva : IValidatableObject
    {
        // Estados de una reserva (catálogo EstadoReserva)
        public const string EstadoPendiente = "PENDIENTE";
        public const string EstadoConfirmada = "CONFIRMADA";
        public const string EstadoCancelada = "CANCELADA";
        public const string EstadoExpirada = "EXPIRADA";

        [BsonIgnore] public string CodigoTexto => string.IsNullOrEmpty(codigoReserva) ? "Sin código" : codigoReserva;
        [BsonIgnore] public string FechaTexto => fechaCreacion.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        [BsonIgnore] public string ExpiraTexto => fechaExpiracion == null ? "No expira" : fechaExpiracion.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        [BsonIgnore] public string ClaseEstado => estado switch
        {
            EstadoConfirmada => "bg-success",
            EstadoPendiente => "text-bg-warning",
            EstadoCancelada => "bg-secondary",
            _ => "bg-dark"
        };

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            // DP-07: la reserva pendiente vence a las 24 horas
            if (fechaExpiracion != null && fechaExpiracion <= fechaCreacion)
                yield return new ValidationResult("La fecha de expiración debe ser posterior a la de creación.", new[] { nameof(fechaExpiracion) });
        }

        // Valida la selección de la pantalla 8. El vuelo debe tener sus asientos ya cargados.
        public static string? ValidarSeleccionAsientos(Vuelo vuelo, List<int>? asientos, int pasajeros)
        {
            if (asientos == null || asientos.Count == 0 || asientos.Count != pasajeros)
                return $"Debe seleccionar exactamente {pasajeros} asiento(s) para continuar.";

            var ocupados = vuelo.Asientos.Where(a => a.Ocupado).Select(a => a.NumeroAsiento).ToHashSet();
            if (asientos.Any(ocupados.Contains))
                return "Alguno de los asientos elegidos ya fue ocupado por otra persona. Elija otros.";

            return null;
        }

        // ---------- LÓGICA DE NEGOCIO: CREACIÓN DE LA RESERVA (pantallas 8, 9 y 10) ----------

        // Valida la selección de vuelo, asientos y datos de pasajeros, resuelve o crea cada
        // Pasajero por documento, y arma la Reserva y sus Asignaciones (todavía sin insertar).
        // Los errores de cada pasajero quedan con la clave "pasajeros[i].campo" para que el
        // ModelState los ubique en el formulario correcto (lista de Pasajero, sin ViewModel).

        // DP-07: las reservas pendientes vencidas pasan a EXPIRADA y liberan sus asientos
        public static async Task ExpirarPendientesAsync(AerolineaMongoContext db)
        {
            var ahora = DateTime.UtcNow;
            var ids = await db.Reservas
                .Find(r => r.estado == EstadoPendiente && r.fechaExpiracion <= ahora)
                .Project(r => r._id)
                .ToListAsync();
            if (ids.Count == 0) return;

            await db.Asignaciones.UpdateManyAsync(
                Builders<Asignacion>.Filter.In(a => a.reservaId, ids),
                Builders<Asignacion>.Update.Set(a => a.estado, Asignacion.EstadoLiberada));

            await db.Reservas.UpdateManyAsync(
                Builders<Reserva>.Filter.In(r => r._id, ids),
                Builders<Reserva>.Update.Set(r => r.estado, EstadoExpirada));
        }
        public static async Task<(Reserva? Reserva, List<Asignacion>? Asignaciones, List<ValidationResult> Errores)> CrearAsync(
            AerolineaMongoContext db, string usuarioId, string vueloId, List<int> asientos, List<Pasajero> datosPasajeros, bool esCliente)
        {
            var errores = new List<ValidationResult>();

            // 1. El vuelo debe existir y estar vendible
            var vuelo = await db.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
            if (vuelo == null)
            {
                errores.Add(new ValidationResult("El vuelo seleccionado ya no existe.", new[] { string.Empty }));
                return (null, null, errores);
            }
            if (!vuelo.EsVendible)
            {
                errores.Add(new ValidationResult("Este vuelo ya no está disponible para la venta.", new[] { string.Empty }));
                return (null, null, errores);
            }
            if (vuelo.aeronave == null)
            {
                errores.Add(new ValidationResult("Este vuelo todavía no tiene una aeronave asignada.", new[] { string.Empty }));
                return (null, null, errores);
            }

            // 2. La cantidad de asientos y de pasajeros debe coincidir y respetar el máximo de cabina
            if (asientos.Count == 0 || asientos.Count != datosPasajeros.Count)
            {
                errores.Add(new ValidationResult("Debe registrar los datos de cada pasajero seleccionado.", new[] { string.Empty }));
                return (null, null, errores);
            }
            if (asientos.Count > Vuelo.MaximoPasajerosBusqueda)
            {
                errores.Add(new ValidationResult($"No se pueden reservar más de {Vuelo.MaximoPasajerosBusqueda} asientos a la vez.", new[] { string.Empty }));
                return (null, null, errores);
            }
            if (asientos.Distinct().Count() != asientos.Count)
            {
                errores.Add(new ValidationResult("No puede seleccionar el mismo asiento más de una vez.", new[] { string.Empty }));
                return (null, null, errores);
            }

            // 3. Cada asiento debe existir en la aeronave del vuelo
            var aeronave = await db.Aeronaves.Find(a => a._id == vuelo.aeronave.aeronaveId).FirstOrDefaultAsync();
            var numerosValidos = aeronave?.asientos.Select(a => a.numeroAsiento).ToHashSet() ?? new HashSet<int>();
            foreach (var numero in asientos.Where(n => !numerosValidos.Contains(n)))
            {
                errores.Add(new ValidationResult($"El asiento #{numero} no existe en esta aeronave.", new[] { string.Empty }));
            }

            // 4. Ningún asiento solicitado puede estar ya ocupado (RF-019/RF-047)
            var ocupadas = await db.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.Eq(a => a.vueloId, vueloId));
            var numerosOcupados = ocupadas.Select(a => a.numeroAsiento).ToHashSet();
            foreach (var numero in asientos.Where(numerosOcupados.Contains))
            {
                errores.Add(new ValidationResult($"El asiento #{numero} ya fue ocupado por otra persona. Elija otro.", new[] { string.Empty }));
            }

            // RF-022: un cliente no puede tener dos reservas activas en el mismo vuelo
            if (esCliente)
            {
                var idsActivas = ocupadas.Select(a => a.reservaId).Distinct().ToList();
                var duplicada = await db.Reservas
                    .Find(Builders<Reserva>.Filter.In(r => r._id, idsActivas)
                        & Builders<Reserva>.Filter.Eq(r => r.usuarioId, usuarioId))
                    .AnyAsync();
                if (duplicada)
                    errores.Add(new ValidationResult("Ya tiene una reserva activa para este vuelo.", new[] { string.Empty }));
            }

            if (errores.Count > 0) return (null, null, errores);

            // 5. Resuelve (o crea) el Pasajero de cada asiento por su documento
            var pasajerosResueltos = new List<Pasajero>();
            for (int i = 0; i < datosPasajeros.Count; i++)
            {
                var (pasajero, erroresPasajero) = await ResolverPasajeroAsync(db, datosPasajeros[i]);
                if (erroresPasajero.Count > 0)
                {
                    foreach (var e in erroresPasajero)
                    {
                        var campo = e.MemberNames.FirstOrDefault() ?? "";
                        errores.Add(new ValidationResult(e.ErrorMessage, new[] { $"pasajeros[{i}].{campo}".TrimEnd('.') }));
                    }
                }
                else
                {
                    pasajerosResueltos.Add(pasajero!);
                }
            }

            if (errores.Count > 0) return (null, null, errores);

            // RF-017: el mismo pasajero no puede ocupar dos asientos del mismo vuelo
            var repetidoEnFormulario = pasajerosResueltos
                .GroupBy(p => p.tipoDocumento.codigo + "|" + p.numeroDocumento)
                .Any(g => g.Count() > 1);
            var yaEnElVuelo = pasajerosResueltos
                .Any(p => p.idSql != 0 && ocupadas.Any(a => a.pasajeroId == p._id));
            if (repetidoEnFormulario || yaEnElVuelo)
            {
                errores.Add(new ValidationResult("Un mismo pasajero no puede ocupar dos asientos en este vuelo.", new[] { string.Empty }));
                return (null, null, errores);
            }

            // 6. Guarda en MongoDB los pasajeros que eran nuevos (los que ya existían no se tocan)
            foreach (var pasajero in pasajerosResueltos.Where(p => p.idSql == 0))
            {
                pasajero.idSql = await db.SiguienteIdSqlAsync(db.Pasajeros, p => p.idSql);
                await db.Pasajeros.InsertOneAsync(pasajero);
            }

            // 7. Arma la Reserva (estado PENDIENTE; vence a las 24 horas, DP-07)
            var idSqlReserva = await db.SiguienteIdSqlAsync(db.Reservas, r => r.idSql);
            var ahora = DateTime.UtcNow;
            var reserva = new Reserva
            {
                _id = ObjectId.GenerateNewId().ToString(),
                idSql = idSqlReserva,
                codigoReserva = "RV" + idSqlReserva.ToString("D8", CultureInfo.InvariantCulture),
                usuarioId = usuarioId,
                fechaCreacion = ahora,
                fechaExpiracion = ahora.AddHours(24),
                estado = EstadoPendiente
            };

            // 8. Arma una Asignacion por cada asiento (estado PENDIENTE; sin check-in todavía)
            var idSqlAsignacion = await db.SiguienteIdSqlAsync(db.Asignaciones, a => a.idSql);
            var asignaciones = new List<Asignacion>();
            for (int i = 0; i < asientos.Count; i++)
            {
                asignaciones.Add(new Asignacion
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = idSqlAsignacion + i,
                    reservaId = reserva._id,
                    pasajeroId = pasajerosResueltos[i]._id,
                    vueloId = vueloId,
                    numeroAsiento = asientos[i],
                    importeTramo = vuelo.ruta.tarifaReferencial,
                    estado = Asignacion.EstadoPendiente,
                    fechaAsignacion = ahora,
                    checkIn = null
                });
            }

            // 9. Inserta la reserva y sus asignaciones (los pasajeros nuevos ya se insertaron en el paso 6)
            await db.Reservas.InsertOneAsync(reserva);
            try
            {
                await db.Asignaciones.InsertManyAsync(asignaciones);
            }
            catch (MongoBulkWriteException<Asignacion>)
            {
                // CP-013: otro cliente ganó el asiento; se deshace esta reserva
                await db.Asignaciones.DeleteManyAsync(a => a.reservaId == reserva._id);
                await db.Reservas.DeleteOneAsync(r => r._id == reserva._id);
                errores.Add(new ValidationResult("Un asiento acaba de ser ocupado por otra persona. Elija otro.", new[] { string.Empty }));
                return (null, null, errores);
            }

            return (reserva, asignaciones, errores);
        }

        // Busca un Pasajero existente por su documento; si no existe, lo valida y lo arma
        // (reutilizando Pasajero.ArmarAsync), pero AÚN NO LO INSERTA en MongoDB.
        private static async Task<(Pasajero? Pasajero, List<ValidationResult> Errores)> ResolverPasajeroAsync(
            AerolineaMongoContext db, Pasajero datos)
        {
            var numero = (datos.numeroDocumento ?? "").Trim().ToUpperInvariant();

            var tipo = await db.Catalogos
                .Find(c => c.tipo == "TipoDocumentoIdentidad" && c.codigo == datos.tipoDocumentoCodigo)
                .FirstOrDefaultAsync();
            if (tipo == null)
            {
                return (null, new List<ValidationResult> {
                    new("Seleccione un tipo de documento válido.", new[] { nameof(Pasajero.tipoDocumentoCodigo) }) });
            }

            var existente = await db.Pasajeros
                .Find(p => p.tipoDocumento.codigo == tipo.codigo && p.numeroDocumento == numero)
                .FirstOrDefaultAsync();
            if (existente != null) return (existente, new List<ValidationResult>());

            // No existe todavía: se valida y arma como pasajero nuevo (su idSql queda en 0
            // hasta el paso 6 de CrearAsync, que es quien lo inserta)
            return await Pasajero.ArmarAsync(db, datos, null);
        }

        // ---------- LÓGICA DE NEGOCIO: CONSULTA Y GESTIÓN (pantallas 13 y 14) ----------

        public static FilterDefinition<Reserva> ArmarFiltro(string? usuarioId, string? estado)
        {
            var fb = Builders<Reserva>.Filter;
            var condiciones = new List<FilterDefinition<Reserva>>();

            if (usuarioId != null) condiciones.Add(fb.Eq(r => r.usuarioId, usuarioId));
            if (!string.IsNullOrWhiteSpace(estado)) condiciones.Add(fb.Eq(r => r.estado, estado));

            return condiciones.Count == 0 ? fb.Empty : fb.And(condiciones);
        }

        // Cancela la reserva y libera sus asientos (RF-020). No se permite si ya está cancelada
        // o si algún pasajero ya hizo check-in (el vuelo ya cuenta con él abordando).
        public static async Task<List<ValidationResult>> CancelarAsync(AerolineaMongoContext db, Reserva reserva)
        {
            var errores = new List<ValidationResult>();

            if (reserva.estado == EstadoCancelada)
            {
                errores.Add(new ValidationResult("Esta reserva ya está cancelada.", new[] { string.Empty }));
                return errores;
            }

            if (reserva.estado == EstadoExpirada)
            {
                errores.Add(new ValidationResult("Esta reserva ya expiró.", new[] { string.Empty }));
                return errores;
            }

            var asignaciones = await Asignacion.DeReservaAsync(db, reserva._id);
            if (asignaciones.Any(a => a.checkIn?.estado == Asignacion.EstadoCheckInCompletado))
            {
                errores.Add(new ValidationResult(
                    "No se puede cancelar: al menos un pasajero ya completó el check-in de su vuelo.", new[] { string.Empty }));
                return errores;
            }

            await db.Reservas.UpdateOneAsync(
                Builders<Reserva>.Filter.Eq(r => r._id, reserva._id),
                Builders<Reserva>.Update.Set(r => r.estado, EstadoCancelada));

            var idsAsignaciones = asignaciones.Where(a => a.estado != Asignacion.EstadoCancelada).Select(a => a._id);
            await db.Asignaciones.UpdateManyAsync(
                Builders<Asignacion>.Filter.In(a => a._id, idsAsignaciones),
                Builders<Asignacion>.Update.Set(a => a.estado, Asignacion.EstadoCancelada));

            // DP-08: si la reserva ya tenía una compra PAGADA, se anula y se emite la nota de crédito
            // académica correspondiente (100% o 80% según falten 48 horas o más para el vuelo). Antes
            // CancelarAsync solo cambiaba estados y no reembolsaba nada.
            var vuelo = asignaciones.Count > 0
                ? await db.Vuelos.Find(v => v._id == asignaciones[0].vueloId).FirstOrDefaultAsync()
                : null;
            if (vuelo != null)
            {
                await Compra.CancelarPorReservaAsync(db, reserva._id, vuelo);
            }

            return errores;
        }
    }

    public class ReservaMetadata
    {
        [Display(Name = "Código de reserva")]
        [StringLength(20, ErrorMessage = "El código no puede superar {1} caracteres.")]
        public string? codigoReserva { get; set; }

        [Display(Name = "Usuario")]
        [Required(ErrorMessage = "El usuario es obligatorio.")]
        public string usuarioId { get; set; } = default!;

        [Display(Name = "Fecha de creación")]
        [Required(ErrorMessage = "La fecha de creación es obligatoria.")]
        [DataType(DataType.DateTime)]
        public DateTime fechaCreacion { get; set; }

        [Display(Name = "Fecha de expiración")]
        [DataType(DataType.DateTime)]
        public DateTime? fechaExpiracion { get; set; }

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        [StringLength(20)]
        public string estado { get; set; } = default!;
    }
}
