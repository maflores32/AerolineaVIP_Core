using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using AerolineaVIP_Core.Data;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de Compra: validaciones (CompraMetadata) y la lógica de negocio del
    // pago simulado (pantalla 11), la confirmación de compra (pantalla 12) y los
    // comprobantes académicos embebidos (pantalla 16).
    [ModelMetadataType(typeof(CompraMetadata))]
    public partial class Compra : IValidatableObject
    {
        // Estados de una compra (catálogo EstadoCompra)
        public const string EstadoPendiente = "PENDIENTE";
        public const string EstadoPagada = "PAGADA";
        public const string EstadoAnulada = "ANULADA";

        // Estados de un pago simulado (catálogo EstadoPago)
        public const string EstadoPagoAprobado = "APROBADO";
        public const string EstadoPagoRechazado = "RECHAZADO";

        // Tipos de comprobante que se emiten al aprobar el pago (catálogo TipoComprobante)
        public const string TipoComprobanteConfirmacion = "CONFIRMACION";
        public const string TipoComprobanteFactura = "FACTURA";
        public const string TipoComprobanteNotaCredito = "NOTA_CREDITO";
        public const string EstadoComprobanteEmitido = "EMITIDO";

        // DP-08: a partir de cuántas horas antes de la salida una cancelación se considera "a tiempo"
        // (reembolso del 100%); por debajo de ese umbral se aplica la penalización del 20%.
        private const int HorasLimiteReembolsoTotal = 48;
        private const decimal PorcentajeReembolsoATiempo = 1.00m;
        private const decimal PorcentajeReembolsoConPenalizacion = 0.80m;

        [BsonIgnore] public string FechaTexto => fechaCompra.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        [BsonIgnore] public string ImporteTexto => "$ " + importe.ToString("N2", CultureInfo.InvariantCulture) + " " + moneda;

        // DP-05: antes "importe" era un solo total sin desglose. Las tarifas de las rutas (DP-04)
        // se siguen tratando como el precio final que paga el pasajero (ya incluyen el IVA), así que
        // el desglose se calcula hacia atrás, sin cambiar ningún monto que ya se venía cobrando.
        public const decimal PorcentajeIva = 0.15m;

        // El total ya incluye el IVA: el desglose se calcula hacia atrás
        public static decimal CalcularSubtotal(decimal total) =>
            Math.Round(total / (1 + PorcentajeIva), 2, MidpointRounding.AwayFromZero);
        public static decimal CalcularIva(decimal total) => total - CalcularSubtotal(total);

        [BsonIgnore] public decimal Subtotal => CalcularSubtotal(importe);
        [BsonIgnore] public decimal Iva => CalcularIva(importe);
        [BsonIgnore] public string SubtotalTexto => "$ " + Subtotal.ToString("N2", CultureInfo.InvariantCulture);
        [BsonIgnore] public string IvaTexto => "$ " + Iva.ToString("N2", CultureInfo.InvariantCulture);

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            // DP-04: la moneda del sistema es USD
            if (!string.IsNullOrEmpty(moneda) && moneda != "USD")
                yield return new ValidationResult("La moneda debe ser USD.", new[] { nameof(moneda) });

            foreach (var p in pagos ?? new List<PagoCompra>())
            {
                // DP-06: pagos simulados, solo se guarda marca, titular y últimos 4 dígitos
                if (!Regex.IsMatch(p.ultimosCuatroDigitos ?? "", @"^\d{4}$"))
                    yield return new ValidationResult("Los últimos dígitos de la tarjeta deben ser exactamente 4 números.", new[] { nameof(pagos) });
                if (p.importe <= 0)
                    yield return new ValidationResult("El importe de cada pago debe ser mayor a cero.", new[] { nameof(pagos) });
            }
        }

        // ---------- LÓGICA DE NEGOCIO: PAGO SIMULADO (pantallas 11 y 12) ----------

        // Procesa el pago simulado de una reserva PENDIENTE. Si el banco simulado aprueba el
        // pago, la compra queda PAGADA, se emiten sus comprobantes y la reserva y sus
        // asignaciones pasan a CONFIRMADA; si lo rechaza, la compra queda PENDIENTE con el
        // intento fallido registrado y la reserva no se toca (se puede reintentar).
        public static async Task<(Compra? Compra, List<ValidationResult> Errores)> ProcesarPagoAsync(
            AerolineaMongoContext db, string reservaId,
            string metodoPagoCodigo, string marcaTarjetaCodigo, string? nombreTitular, string? numeroTarjeta, string? cvv, string claveIdempotencia)
        {
            var errores = new List<ValidationResult>();

            if (string.IsNullOrWhiteSpace(claveIdempotencia))
            {
                errores.Add(new ValidationResult("Vuelva a abrir la pantalla de pago.", new[] { string.Empty }));
                return (null, errores);
            }

            // CP-028: si este envío ya se procesó, se devuelve la misma compra sin cobrar otra vez
            var previa = await db.Compras
                .Find(c => c.claveIdempotencia == claveIdempotencia && c.reservaId == reservaId)
                .FirstOrDefaultAsync();
            if (previa != null) return (previa, errores);

            var reserva = await db.Reservas.Find(r => r._id == reservaId).FirstOrDefaultAsync();
            if (reserva == null)
            {
                errores.Add(new ValidationResult("La reserva no existe.", new[] { string.Empty }));
                return (null, errores);
            }
            if (reserva.estado != Reserva.EstadoPendiente)
            {
                errores.Add(new ValidationResult("Esta reserva ya no está pendiente de pago.", new[] { string.Empty }));
                return (null, errores);
            }

            var asignaciones = await Asignacion.DeReservaAsync(db, reservaId);
            if (asignaciones.Count == 0)
            {
                errores.Add(new ValidationResult("La reserva no tiene asientos registrados.", new[] { string.Empty }));
                return (null, errores);
            }

            var metodo = await db.Catalogos.Find(c => c.tipo == "MetodoPago" && c.codigo == metodoPagoCodigo && c.activo == true).FirstOrDefaultAsync();
            if (metodo == null)
                errores.Add(new ValidationResult("Seleccione un método de pago válido.", new[] { "metodoPagoCodigo" }));

            var marca = await db.Catalogos.Find(c => c.tipo == "MarcaTarjeta" && c.codigo == marcaTarjetaCodigo && c.activa == true).FirstOrDefaultAsync();
            if (marca == null)
                errores.Add(new ValidationResult("Seleccione una marca de tarjeta válida.", new[] { "marcaTarjetaCodigo" }));

            var numeroLimpio = Regex.Replace(numeroTarjeta ?? "", @"\s", "");
            if (marca != null && (numeroLimpio.Length != (marca.longitudNumero ?? 16) || !numeroLimpio.All(char.IsAsciiDigit)))
            {
                errores.Add(new ValidationResult(
                    $"El número de tarjeta debe tener {marca.longitudNumero ?? 16} dígitos para {marca.descripcion}.", new[] { "numeroTarjeta" }));
            }
            if (marca != null && (string.IsNullOrWhiteSpace(cvv) || cvv.Length != (marca.longitudCodigoSeguridad ?? 3) || !cvv.All(char.IsAsciiDigit)))
            {
                errores.Add(new ValidationResult(
                    $"El código de seguridad debe tener {marca.longitudCodigoSeguridad ?? 3} dígitos.", new[] { "cvv" }));
            }
            if (string.IsNullOrWhiteSpace(nombreTitular))
                errores.Add(new ValidationResult("El nombre del titular es obligatorio.", new[] { "nombreTitular" }));

            if (errores.Count > 0) return (null, errores);

            var importe = Asignacion.CalcularTotal(asignaciones);
            var ultimosCuatro = numeroLimpio.Length >= 4 ? numeroLimpio[^4..] : numeroLimpio.PadLeft(4, '0');

            // Simulación académica del banco (DP-06): se rechaza solo la tarjeta de prueba
            // terminada en 0000, igual que en los datos de ejemplo cargados en MongoDB.
            var aprobado = ultimosCuatro != "0000";

            var idSqlCompra = await db.SiguienteIdSqlAsync(db.Compras, c => c.idSql);
            var idSqlPago = await SiguienteIdSqlPagoAsync(db);
            var ahora = DateTime.UtcNow;

            var pago = new PagoCompra
            {
                idSql = idSqlPago,
                fechaPago = ahora,
                importe = importe,
                estado = aprobado ? EstadoPagoAprobado : EstadoPagoRechazado,
                metodoPago = metodoPagoCodigo,
                marcaTarjeta = marcaTarjetaCodigo,
                ultimosCuatroDigitos = ultimosCuatro,
                nombreTitular = nombreTitular!.Trim(),
                codigoOperacion = "SIM-" + reserva.codigoReserva + "-" + idSqlPago.ToString("D2", CultureInfo.InvariantCulture),
                esSimulado = true,
                mensajeResultado = aprobado
                    ? "Pago simulado aprobado (dato de demostración)."
                    : "Pago simulado rechazado (dato de demostración)."
            };

            var comprobantes = new List<ComprobanteCompra>();
            if (aprobado)
            {
                var idSqlComprobante = await SiguienteIdSqlComprobanteAsync(db);
                comprobantes.Add(new ComprobanteCompra
                {
                    idSql = idSqlComprobante,
                    tipo = TipoComprobanteConfirmacion,
                    numero = "CNF-" + idSqlCompra.ToString("D6", CultureInfo.InvariantCulture),
                    fechaEmision = ahora,
                    estado = EstadoComprobanteEmitido
                });
                comprobantes.Add(new ComprobanteCompra
                {
                    idSql = idSqlComprobante + 1,
                    tipo = TipoComprobanteFactura,
                    numero = "ACAD-" + idSqlCompra.ToString("D6", CultureInfo.InvariantCulture),
                    fechaEmision = ahora,
                    estado = EstadoComprobanteEmitido
                });
            }

            var compra = new Compra
            {
                _id = ObjectId.GenerateNewId().ToString(),
                idSql = idSqlCompra,
                reservaId = reservaId,
                fechaCompra = ahora,
                importe = importe,
                moneda = "USD",
                estado = aprobado ? EstadoPagada : EstadoPendiente,
                claveIdempotencia = claveIdempotencia,
                pagos = new List<PagoCompra> { pago },
                comprobantes = comprobantes
            };

            try
            {
                await db.Compras.InsertOneAsync(compra);
            }
            catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                errores.Add(new ValidationResult("El pago ya se está procesando. Revise sus comprobantes.", new[] { string.Empty }));
                return (null, errores);
            }

            if (aprobado)
            {
                await db.Reservas.UpdateOneAsync(
                    Builders<Reserva>.Filter.Eq(r => r._id, reservaId),
                    Builders<Reserva>.Update.Set(r => r.estado, Reserva.EstadoConfirmada));
                await Asignacion.ConfirmarPorReservaAsync(db, reservaId);
            }
            else
            {
                errores.Add(new ValidationResult(pago.mensajeResultado!, new[] { string.Empty }));
            }

            return (compra, errores);
        }

        // CP-028: índice único para que no se repita una compra con la misma clave
        public static async Task CrearIndiceIdempotenciaAsync(AerolineaMongoContext db) =>
            await db.Compras.Indexes.CreateOneAsync(new CreateIndexModel<Compra>(
                Builders<Compra>.IndexKeys.Ascending(c => c.claveIdempotencia),
                new CreateIndexOptions { Unique = true, Name = "ux_clave_idempotencia" }));

        // ---------- LÓGICA DE NEGOCIO: CANCELACIÓN Y REEMBOLSO (DP-08) ----------

        // La invoca Reserva.CancelarAsync. Si la reserva tenía una compra PAGADA, la anula y emite
        // una Nota de Crédito Académica ('NC-ACAD-XXXXXX'): 100% del importe si faltan 48 horas o
        // más para la salida del vuelo, 80% (penalización del 20%) si faltan menos. Si la reserva
        // seguía PENDIENTE (sin compra pagada), no hay nada que reembolsar y no hace nada.
        public static async Task CancelarPorReservaAsync(AerolineaMongoContext db, string reservaId, Vuelo vuelo)
        {
            var compra = await db.Compras
                .Find(c => c.reservaId == reservaId && c.estado == EstadoPagada)
                .FirstOrDefaultAsync();
            if (compra == null) return;

            var horasRestantes = (vuelo.SalidaProgramada() - Vuelo.AhoraEcuador()).TotalHours;

            var porcentaje = horasRestantes >= HorasLimiteReembolsoTotal
                ? PorcentajeReembolsoATiempo
                : PorcentajeReembolsoConPenalizacion;
            var montoCredito = Math.Round(compra.importe * porcentaje, 2, MidpointRounding.AwayFromZero);

            var notaCredito = new ComprobanteCompra
            {
                idSql = await SiguienteIdSqlComprobanteAsync(db),
                tipo = TipoComprobanteNotaCredito,
                numero = "NC-ACAD-" + compra.idSql.ToString("D6", CultureInfo.InvariantCulture),
                fechaEmision = DateTime.UtcNow,
                estado = EstadoComprobanteEmitido,
                montoCredito = montoCredito
            };

            await db.Compras.UpdateOneAsync(
                Builders<Compra>.Filter.Eq(c => c._id, compra._id),
                Builders<Compra>.Update
                    .Set(c => c.estado, EstadoAnulada)
                    .Push(c => c.comprobantes, notaCredito));
        }

        private static async Task<int> SiguienteIdSqlPagoAsync(AerolineaMongoContext db)
        {
            var compras = await db.Compras.Find(Builders<Compra>.Filter.Empty).Project(c => c.pagos).ToListAsync();
            var maximo = compras.SelectMany(p => p).Select(p => p.idSql).DefaultIfEmpty(0).Max();
            return maximo + 1;
        }

        private static async Task<int> SiguienteIdSqlComprobanteAsync(AerolineaMongoContext db)
        {
            var compras = await db.Compras.Find(Builders<Compra>.Filter.Empty).Project(c => c.comprobantes).ToListAsync();
            var maximo = compras.SelectMany(c => c).Select(c => c.idSql).DefaultIfEmpty(0).Max();
            return maximo + 1;
        }

        // ---------- LÓGICA DE NEGOCIO: COMPROBANTES (pantalla 16) ----------

        // Compras pagadas de las reservas de un usuario (o de todas, si usuarioId es null:
        // uso del counter/administrador), opcionalmente filtradas por código de reserva.
        public static async Task<List<Compra>> ObtenerComprasConComprobantesAsync(
            AerolineaMongoContext db, string? usuarioId, string? codigoReserva)
        {
            var filtroReservas = Reserva.ArmarFiltro(usuarioId, null);
            if (!string.IsNullOrWhiteSpace(codigoReserva))
            {
                filtroReservas &= Builders<Reserva>.Filter.Eq(r => r.codigoReserva, codigoReserva.Trim());
            }

            var idsReservas = await db.Reservas.Find(filtroReservas).Project(r => r._id).ToListAsync();
            if (idsReservas.Count == 0) return new List<Compra>();

            // DP-08: una compra ANULADA con nota de crédito también debe poder consultarse e
            // imprimirse (antes solo se traían las PAGADA, y la nota de crédito se perdía de vista).
            var filtroCompras = Builders<Compra>.Filter.In(c => c.reservaId, idsReservas) &
                Builders<Compra>.Filter.Or(
                    Builders<Compra>.Filter.Eq(c => c.estado, EstadoPagada),
                    Builders<Compra>.Filter.ElemMatch(c => c.comprobantes, co => co.tipo == TipoComprobanteNotaCredito));

            return await db.Compras
                .Find(filtroCompras)
                .SortByDescending(c => c.fechaCompra)
                .ToListAsync();
        }

        // MOD-12: últimas compras para el panel
        public static async Task<List<Compra>> RecientesAsync(AerolineaMongoContext db, int cantidad = 5) =>
            await db.Compras.Find(Builders<Compra>.Filter.Empty)
                .SortByDescending(c => c.fechaCompra)
                .Limit(cantidad)
                .ToListAsync();

        // RF-046: compras, pagos y cancelaciones del período (fechas en hora de Ecuador)
        public static async Task<(int Compras, decimal TotalCompras, int PagosAprobados, int PagosRechazados,
            int ReservasCanceladas, int NotasCredito, decimal TotalDevuelto)>
            ResumenComercialAsync(AerolineaMongoContext db, DateTime desde, DateTime hasta)
        {
            bool EnRango(DateTime utc) => utc.AddHours(-5).Date >= desde.Date && utc.AddHours(-5).Date <= hasta.Date;

            var todas = await db.Compras.Find(Builders<Compra>.Filter.Empty).ToListAsync();
            var compras = todas.Where(c => c.estado != EstadoPendiente && EnRango(c.fechaCompra)).ToList();
            var pagos = todas.SelectMany(c => c.pagos).Where(p => EnRango(p.fechaPago)).ToList();
            var notas = todas.SelectMany(c => c.comprobantes)
                .Where(n => n.tipo == TipoComprobanteNotaCredito && EnRango(n.fechaEmision))
                .ToList();

            var canceladas = await db.Reservas.Find(r => r.estado == Reserva.EstadoCancelada).ToListAsync();

            return (compras.Count, compras.Sum(c => c.importe),
                pagos.Count(p => p.estado == EstadoPagoAprobado),
                pagos.Count(p => p.estado == EstadoPagoRechazado),
                canceladas.Count(r => EnRango(r.fechaCreacion)),
                notas.Count, notas.Sum(n => n.montoCredito ?? 0m));
        }
    }

    public class CompraMetadata
    {
        [Display(Name = "Reserva")]
        [Required(ErrorMessage = "La reserva es obligatoria.")]
        public string reservaId { get; set; } = default!;

        [Display(Name = "Fecha de compra")]
        [Required(ErrorMessage = "La fecha de compra es obligatoria.")]
        [DataType(DataType.DateTime)]
        public DateTime fechaCompra { get; set; }

        [Display(Name = "Importe")]
        [Range(typeof(decimal), "0.01", "100000", ErrorMessage = "El importe debe estar entre {1} y {2}.")]
        [DataType(DataType.Currency)]
        public decimal importe { get; set; }

        [Display(Name = "Moneda")]
        [Required(ErrorMessage = "La moneda es obligatoria.")]
        [StringLength(3, MinimumLength = 3, ErrorMessage = "La moneda debe tener 3 letras.")]
        public string moneda { get; set; } = default!;

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        [StringLength(20)]
        public string estado { get; set; } = default!;

        [Display(Name = "Clave de idempotencia")]
        [Required(ErrorMessage = "La clave de idempotencia es obligatoria.")]
        [StringLength(80)]
        public string claveIdempotencia { get; set; } = default!;
    }
}
