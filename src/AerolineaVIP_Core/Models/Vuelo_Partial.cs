using System.ComponentModel.DataAnnotations;
using System.Globalization;
using AerolineaVIP_Core.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de Vuelo: validaciones (a través de VueloMetadata) y lógica de negocio del vuelo:
    // armado del documento embebido, búsqueda pública, ocupación y mapa de asientos.
    // La entidad (Vuelo.cs) solo declara los campos que se guardan en MongoDB.
    [ModelMetadataType(typeof(VueloMetadata))]
    public partial class Vuelo
    {
        // Estados en los que un vuelo se puede consultar y vender (MOD-02)
        public static readonly string[] EstadosVendibles = { "PROGRAMADO", "CONFIRMADO" };

        // Límite de pasajeros del buscador público: capacidad máxima de la cabina
        public const int MaximoPasajerosBusqueda = 7;

        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        [BsonIgnore]
        public int? frecuenciaIdSql { get; set; }

        [BsonIgnore]
        public string? aeronaveId { get; set; }

        // Clase de apoyo para mostrar el mapa de asientos (pantallas 7 y 8).
        // NumeroAsiento es el mismo que usa Asignacion.numeroAsiento: es lo que se envía
        // al seleccionar un asiento, no el código de texto (que es solo para mostrar).
        public class AsientoVuelo
        {
            public int NumeroAsiento { get; set; }
            public string Codigo { get; set; } = "";
            public int Fila { get; set; }
            public string Lado { get; set; } = "";
            public string Ubicacion { get; set; } = "";
            public bool Ocupado { get; set; }
            public string EstadoTexto => Ocupado ? "Ocupado" : "Disponible";
            public string ClaseEstado => Ocupado ? "text-bg-danger" : "text-bg-success";
        }

        // ---------- DATOS CALCULADOS PARA LAS VISTAS ----------
        [BsonIgnore, ValidateNever]
        public int AsientosOcupados { get; set; }

        [BsonIgnore, ValidateNever]
        public List<AsientoVuelo> Asientos { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public decimal Precio => ruta.tarifaReferencial;

        [BsonIgnore, ValidateNever]
        public string PrecioTexto => "$ " + Precio.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string RutaTexto => ruta.origen.codigoIATA + " → " + ruta.destino.codigoIATA;

        [BsonIgnore, ValidateNever]
        public string OrigenTexto => ruta.origen.nombre + " (" + ruta.origen.localidad + ")";

        [BsonIgnore, ValidateNever]
        public string DestinoTexto => ruta.destino.nombre + " (" + ruta.destino.localidad + ")";

        [BsonIgnore, ValidateNever]
        public string FechaTexto => fechaOperacion.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string DiaTexto => Ruta.NombreDia(frecuencia.diaSemana);

        [BsonIgnore, ValidateNever]
        public string HorarioTexto => Ruta.Hora(frecuencia.horaSalida) + " - " + Ruta.Hora(frecuencia.horaLlegada);

        [BsonIgnore, ValidateNever]
        public bool TieneAeronave => aeronave != null;

        [BsonIgnore, ValidateNever]
        public string AeronaveTexto => aeronave == null
            ? "Sin aeronave asignada"
            : aeronave.matricula + " · " + aeronave.fabricante + " " + aeronave.modelo;

        [BsonIgnore, ValidateNever]
        public int? Capacidad => aeronave?.capacidadAsientos;

        [BsonIgnore, ValidateNever]
        public int? AsientosDisponibles => aeronave == null ? null : Math.Max(0, aeronave.capacidadAsientos - AsientosOcupados);

        [BsonIgnore, ValidateNever]
        public string DisponibilidadTexto => AsientosDisponibles == null ? "Sin aeronave" : AsientosDisponibles + " de " + Capacidad;

        [BsonIgnore, ValidateNever]
        public string ClaseDisponibilidad => AsientosDisponibles == null
            ? "text-bg-secondary"
            : AsientosDisponibles == 0 ? "text-bg-danger" : "text-bg-success";

        // Métricas de ocupación y ventas (reporte de la pantalla 21)
        [BsonIgnore, ValidateNever]
        public decimal IngresosEstimados => AsientosOcupados * ruta.tarifaReferencial;

        [BsonIgnore, ValidateNever]
        public string IngresosEstimadosTexto => "$ " + IngresosEstimados.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public int PorcentajeOcupacion => Capacidad is > 0 ? (int)Math.Round(AsientosOcupados * 100d / Capacidad.Value) : 0;

        [BsonIgnore, ValidateNever]
        public string ClaseOcupacion => PorcentajeOcupacion >= 50 ? "bg-success" : "bg-warning text-dark";

        [BsonIgnore, ValidateNever]
        public bool EsVendible => EstadosVendibles.Contains(estado) && fechaOperacion >= HoyUtc();

        // ---------- LÓGICA DE NEGOCIO: OCUPACIÓN Y ASIENTOS ----------

        // Medianoche de hoy en UTC: las fechas de operación se guardan a las 00:00 UTC
        public static DateTime HoyUtc() => DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Utc);

        // Los horarios de vuelo están en hora de Ecuador continental (UTC-5, sin horario de verano)
        public static DateTime AhoraEcuador() => DateTime.UtcNow.AddHours(-5);

        public DateTime SalidaProgramada() =>
            fechaOperacion.Date + TimeSpan.Parse(frecuencia.horaSalida, System.Globalization.CultureInfo.InvariantCulture);

        // Cuenta cuántos asientos ocupa cada vuelo y lo asigna a cada vuelo de la lista
        public static void CalcularOcupacion(IEnumerable<Vuelo> vuelos, IEnumerable<Asignacion> asignacionesQueOcupan)
        {
            var ocupadosPorVuelo = asignacionesQueOcupan
                .GroupBy(a => a.vueloId)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var vuelo in vuelos)
            {
                vuelo.AsientosOcupados = ocupadosPorVuelo.GetValueOrDefault(vuelo._id, 0);
            }
        }

        // Arma el listado de asientos de la aeronave marcando los ocupados
        public void CalcularAsientos(Aeronave? aeronaveCompleta, IEnumerable<Asignacion> asignacionesQueOcupan)
        {
            var numerosOcupados = asignacionesQueOcupan
                .Where(a => a.vueloId == _id)
                .Select(a => a.numeroAsiento)
                .ToHashSet();

            AsientosOcupados = numerosOcupados.Count;
            Asientos = aeronaveCompleta == null
                ? new List<AsientoVuelo>()
                : aeronaveCompleta.asientos
                    .OrderBy(a => a.numeroAsiento)
                    .Select(a => new AsientoVuelo
                    {
                        NumeroAsiento = a.numeroAsiento,
                        Codigo = a.codigo,
                        Fila = a.fila,
                        Lado = a.lado,
                        Ubicacion = a.ubicacion,
                        Ocupado = numerosOcupados.Contains(a.numeroAsiento)
                    })
                    .ToList();
        }

        // Carga de MongoDB la aeronave y las asignaciones de este vuelo y calcula su mapa de asientos
        public async Task CargarAsientosAsync(AerolineaMongoContext db)
        {
            Aeronave? aeronaveCompleta = null;
            if (aeronave != null)
            {
                aeronaveCompleta = await db.Aeronaves
                    .Find(a => a._id == aeronave.aeronaveId)
                    .FirstOrDefaultAsync();
            }

            var asignaciones = await db.ObtenerAsignacionesQueOcupanAsync(
                Builders<Asignacion>.Filter.Eq(a => a.vueloId, _id));

            CalcularAsientos(aeronaveCompleta, asignaciones);
        }

        // Carga la ocupación de una lista de vuelos con una sola consulta
        public static async Task CargarOcupacionAsync(AerolineaMongoContext db, List<Vuelo> vuelos)
        {
            if (vuelos.Count == 0) return;

            var asignaciones = await db.ObtenerAsignacionesQueOcupanAsync(
                Builders<Asignacion>.Filter.In(a => a.vueloId, vuelos.Select(v => v._id)));

            CalcularOcupacion(vuelos, asignaciones);
        }

        // ---------- LÓGICA DE NEGOCIO: BÚSQUEDA PÚBLICA (pantallas 5 y 6) ----------
        // El formulario de búsqueda no es una colección de Mongo, así que no tiene una clase
        // propia (Entidad+Parcial sería un ViewModel disfrazado): el controlador recibe los
        // campos sueltos y toda la validación y el armado del filtro viven aquí.

        // Código IATA en mayúsculas y sin espacios; vacío pasa a null
        private static string? NormalizarCodigoIATA(string? codigo) =>
            string.IsNullOrWhiteSpace(codigo) ? null : codigo.Trim().ToUpperInvariant();

        // Valida los filtros del buscador público (pantallas 5 y 6)
        public static List<ValidationResult> ValidarBusqueda(string? origen, string? destino, DateTime? fecha, int pasajeros)
        {
            origen = NormalizarCodigoIATA(origen);
            destino = NormalizarCodigoIATA(destino);

            var errores = new List<ValidationResult>();

            if (origen != null && origen.Length != 3)
                errores.Add(new ValidationResult("El origen debe ser un código IATA de 3 letras.", new[] { "origen" }));

            if (destino != null && destino.Length != 3)
                errores.Add(new ValidationResult("El destino debe ser un código IATA de 3 letras.", new[] { "destino" }));

            if (origen != null && destino != null && origen == destino)
                errores.Add(new ValidationResult("El origen y el destino deben ser distintos.", new[] { "destino" }));

            if (fecha.HasValue && fecha.Value.Date < DateTime.Today)
                errores.Add(new ValidationResult("La fecha de viaje no puede ser anterior a hoy.", new[] { "fecha" }));

            if (pasajeros < 1 || pasajeros > MaximoPasajerosBusqueda)
            {
                errores.Add(new ValidationResult(
                    $"La cantidad de pasajeros debe estar entre 1 y {MaximoPasajerosBusqueda}.", new[] { "pasajeros" }));
            }

            return errores;
        }

        // Filtro de MongoDB: solo vuelos vendibles, desde hoy, que cumplan los criterios elegidos
        public static FilterDefinition<Vuelo> ArmarFiltroBusqueda(string? origen, string? destino, DateTime? fecha)
        {
            origen = NormalizarCodigoIATA(origen);
            destino = NormalizarCodigoIATA(destino);

            var fb = Builders<Vuelo>.Filter;
            var condiciones = new List<FilterDefinition<Vuelo>>
            {
                fb.In(v => v.estado, EstadosVendibles),
                fb.Gte(v => v.fechaOperacion, HoyUtc())
            };

            if (origen != null) condiciones.Add(fb.Eq(v => v.ruta.origen.codigoIATA, origen));
            if (destino != null) condiciones.Add(fb.Eq(v => v.ruta.destino.codigoIATA, destino));

            if (fecha.HasValue)
            {
                // Las fechas de operación se guardan a las 00:00 UTC: se compara el día completo
                var dia = DateTime.SpecifyKind(fecha.Value.Date, DateTimeKind.Utc);
                condiciones.Add(fb.Gte(v => v.fechaOperacion, dia));
                condiciones.Add(fb.Lt(v => v.fechaOperacion, dia.AddDays(1)));
            }

            return fb.And(condiciones);
        }

        // Devuelve los vuelos vendibles que cumplen el filtro y tienen asientos para todos los pasajeros
        public static async Task<List<Vuelo>> BuscarAsync(
            AerolineaMongoContext db, string? origen, string? destino, DateTime? fecha, int pasajeros)
        {
            var vuelos = await db.Vuelos
                .Find(ArmarFiltroBusqueda(origen, destino, fecha))
                .SortBy(v => v.fechaOperacion).ThenBy(v => v.frecuencia.horaSalida)
                .ToListAsync();

            await CargarOcupacionAsync(db, vuelos);

            // Un vuelo sin aeronave no se puede vender: AsientosDisponibles es null
            var pasajerosEfectivos = pasajeros is >= 1 and <= MaximoPasajerosBusqueda ? pasajeros : 1;
            return vuelos.Where(v => v.AsientosDisponibles >= pasajerosEfectivos).ToList();
        }

        // ---------- LÓGICA DE NEGOCIO: ARMADO DEL DOCUMENTO (reglas RF-011, RF-019, RF-020, RF-047) ----------

        // Valida las reglas de negocio y devuelve el documento con los datos EMBEBIDOS.
        // Si alguna regla falla, devuelve el vuelo en null y la lista de errores para el ModelState.
        public static async Task<(Vuelo? Vuelo, List<ValidationResult> Errores)> ArmarAsync(
            AerolineaMongoContext db, Vuelo form, Vuelo? original)
        {
            var errores = new List<ValidationResult>();

            // 1. Ruta y frecuencia elegidas (la frecuencia vive embebida dentro de la ruta)
            var ruta = await db.Rutas
                .Find(Builders<Ruta>.Filter.ElemMatch(r => r.frecuencias, f => f.idSql == form.frecuenciaIdSql))
                .FirstOrDefaultAsync();
            if (ruta == null)
            {
                errores.Add(new ValidationResult("Seleccione una frecuencia válida.", new[] { nameof(frecuenciaIdSql) }));
                return (null, errores);
            }
            var frecuencia = ruta.frecuencias.First(f => f.idSql == form.frecuenciaIdSql);

            // Fecha sin hora y en UTC, igual que los vuelos cargados por el script
            var fecha = DateTime.SpecifyKind(form.fechaOperacion.Date, DateTimeKind.Utc);

            // 2. La fecha debe caer en el día de la frecuencia (1 = lunes ... 7 = domingo) - RF-011 / RT-02
            int dia = ((int)fecha.DayOfWeek + 6) % 7 + 1;
            if (dia != frecuencia.diaSemana)
            {
                errores.Add(new ValidationResult(
                    $"La fecha cae {Ruta.NombreDia(dia)}, pero esta frecuencia opera los {Ruta.NombreDia(frecuencia.diaSemana)}.",
                    new[] { nameof(fechaOperacion) }));
            }

            // 3. Los vuelos nuevos solo sobre rutas y frecuencias activas
            if (original == null && (!frecuencia.activa || !ruta.activa))
            {
                errores.Add(new ValidationResult("La ruta o la frecuencia está inactiva.", new[] { nameof(frecuenciaIdSql) }));
            }

            // 4. El estado debe existir en el catálogo
            var estadoValido = await db.Catalogos
                .Find(c => c.tipo == "EstadoVuelo" && c.codigo == form.estado)
                .AnyAsync();
            if (!estadoValido)
            {
                errores.Add(new ValidationResult("Seleccione un estado válido.", new[] { nameof(estado) }));
            }

            // 5. No se repite la misma frecuencia en la misma fecha
            var filtroDuplicado = Builders<Vuelo>.Filter.Eq(v => v.frecuencia.idSql, frecuencia.idSql)
                                & Builders<Vuelo>.Filter.Eq(v => v.fechaOperacion, fecha);
            if (original != null)
            {
                filtroDuplicado &= Builders<Vuelo>.Filter.Ne(v => v._id, original._id);
            }
            if (await db.Vuelos.Find(filtroDuplicado).AnyAsync())
            {
                errores.Add(new ValidationResult("Ya existe un vuelo de esta frecuencia en esa fecha.", new[] { nameof(fechaOperacion) }));
            }

            // 6. Aeronave (opcional): disponible y sin horarios cruzados ese día (RF-019 / RF-020 / RF-047)
            Aeronave? aeronaveElegida = null;
            if (!string.IsNullOrEmpty(form.aeronaveId))
            {
                if (ObjectId.TryParse(form.aeronaveId, out _))
                {
                    aeronaveElegida = await db.Aeronaves.Find(a => a._id == form.aeronaveId).FirstOrDefaultAsync();
                }

                if (aeronaveElegida == null)
                {
                    errores.Add(new ValidationResult("Seleccione una aeronave válida.", new[] { nameof(aeronaveId) }));
                }
                else
                {
                    bool cambiaAeronave = original?.aeronave?.aeronaveId != aeronaveElegida._id;
                    if (cambiaAeronave && aeronaveElegida.estado != "DISPONIBLE")
                    {
                        errores.Add(new ValidationResult("La aeronave seleccionada no está disponible.", new[] { nameof(aeronaveId) }));
                    }

                    if (form.estado != "CANCELADO")
                    {
                        // DP-03: antes solo se rechazaba el solape exacto de horario; ahora además se exige
                        // el margen mínimo de preparación en tierra entre dos vuelos de la misma aeronave.
                        var margen = MargenMinimoPreparacion(ruta.origen.codigoIATA, ruta.destino.codigoIATA);
                        var cruce = await BuscarCruceAsync(db, aeronaveElegida, frecuencia, fecha, original, margen);
                        if (cruce != null)
                        {
                            errores.Add(new ValidationResult(
                                $"La aeronave {aeronaveElegida.matricula} ya tiene el vuelo {cruce.RutaTexto} de {cruce.HorarioTexto} ese día " +
                                $"y no queda el margen mínimo de {margen.TotalMinutes:0} minutos en tierra entre un vuelo y el siguiente.",
                                new[] { nameof(aeronaveId) }));
                        }
                    }
                }
            }

            // 7. Un vuelo con asientos asignados no cambia su programación ni pierde la aeronave
            if (original != null)
            {
                bool cambiaProgramacion = original.frecuencia.idSql != frecuencia.idSql || original.fechaOperacion != fecha;
                bool quitaAeronave = original.aeronave != null && aeronaveElegida == null;

                if ((cambiaProgramacion || quitaAeronave) && await TieneAsignacionesAsync(db, original._id))
                {
                    errores.Add(new ValidationResult(
                        "El vuelo tiene asientos asignados: no se puede cambiar su frecuencia o fecha, ni quitarle la aeronave.",
                        new[] { string.Empty }));
                }
            }

            if (errores.Count > 0)
            {
                return (null, errores);
            }

            // 8. Armar el documento: se COPIAN (embeben) los datos de la ruta, la frecuencia y la aeronave
            var vuelo = new Vuelo
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0, // en Create se asigna antes de insertar
                fechaOperacion = fecha,
                estado = form.estado,
                ruta = new RutaVuelo
                {
                    rutaId = ruta._id,
                    tarifaReferencial = ruta.tarifaReferencial,
                    origen = ruta.origen,
                    destino = ruta.destino
                },
                frecuencia = new FrecuenciaVuelo
                {
                    idSql = frecuencia.idSql,
                    diaSemana = frecuencia.diaSemana,
                    horaSalida = frecuencia.horaSalida,
                    horaLlegada = frecuencia.horaLlegada
                },
                aeronave = aeronaveElegida == null ? null : new AeronaveVuelo
                {
                    aeronaveId = aeronaveElegida._id,
                    matricula = aeronaveElegida.matricula,
                    modelo = aeronaveElegida.modelo.nombre,
                    fabricante = aeronaveElegida.modelo.fabricante,
                    capacidadAsientos = aeronaveElegida.modelo.capacidadAsientos
                }
            };

            return (vuelo, errores);
        }

        // DP-03: tiempo mínimo de preparación en tierra entre dos vuelos de la misma aeronave.
        // 45 minutos en aeropuertos continentales; 60 minutos si el tramo toca Galápagos (GPS/DP-01),
        // por el reabastecimiento de combustible y el catering VIP adicional de ese destino insular.
        private static TimeSpan MargenMinimoPreparacion(string origenIATA, string destinoIATA) =>
            origenIATA == "GPS" || destinoIATA == "GPS"
                ? TimeSpan.FromMinutes(60)
                : TimeSpan.FromMinutes(45);

        // Otro vuelo de la misma aeronave, el mismo día, cuyo horario se solapa con el nuevo o no deja
        // el margen mínimo de preparación en tierra (DP-03) antes o después de él.
        // Gracias al embebido, el horario de cada vuelo ya viene en su documento.
        private static async Task<Vuelo?> BuscarCruceAsync(
            AerolineaMongoContext db, Aeronave aeronaveElegida, FrecuenciaRuta frecuencia, DateTime fecha, Vuelo? original, TimeSpan margen)
        {
            var filtro = Builders<Vuelo>.Filter.Eq(v => v.aeronave!.aeronaveId, aeronaveElegida._id)
                       & Builders<Vuelo>.Filter.Eq(v => v.fechaOperacion, fecha)
                       & Builders<Vuelo>.Filter.Ne(v => v.estado, "CANCELADO");
            if (original != null)
            {
                filtro &= Builders<Vuelo>.Filter.Ne(v => v._id, original._id);
            }

            var mismoDia = await db.Vuelos.Find(filtro).ToListAsync();
            var salida = TimeSpan.Parse(frecuencia.horaSalida, CultureInfo.InvariantCulture);
            var llegada = TimeSpan.Parse(frecuencia.horaLlegada, CultureInfo.InvariantCulture);

            return mismoDia.FirstOrDefault(o =>
            {
                var otraSalida = TimeSpan.Parse(o.frecuencia.horaSalida, CultureInfo.InvariantCulture);
                var otraLlegada = TimeSpan.Parse(o.frecuencia.horaLlegada, CultureInfo.InvariantCulture);
                var margenOtro = MargenMinimoPreparacion(o.ruta.origen.codigoIATA, o.ruta.destino.codigoIATA);
                var margenRequerido = margen > margenOtro ? margen : margenOtro;

                // El nuevo vuelo debe salir después de (llegada del otro + margen), o llegar antes de
                // (salida del otro - margen); si ninguna de las dos se cumple, no hay tiempo suficiente.
                return !(salida >= otraLlegada + margenRequerido || llegada + margenRequerido <= otraSalida);
            });
        }

        // Mongo no tiene claves foráneas: las referencias se revisan a mano antes de eliminar
        public static async Task<bool> TieneAsignacionesAsync(AerolineaMongoContext db, string vueloId) =>
            await db.Asignaciones.Find(a => a.vueloId == vueloId).AnyAsync();

        public static async Task<bool> EstaEnItinerarioAsync(AerolineaMongoContext db, string vueloId) =>
            await db.Itinerarios
                .Find(Builders<Itinerario>.Filter.ElemMatch(i => i.tramos, t => t.vueloId == vueloId))
                .AnyAsync();
    }

    // ---------- METADATA: validaciones y nombres para mostrar ----------
    // Mismos nombres de propiedad que la entidad. Solo lleva Data Annotations.
    public class VueloMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Fecha de operación")]
        [Required(ErrorMessage = "La fecha de operación es obligatoria.")]
        [DataType(DataType.Date)]
        public DateTime fechaOperacion { get; set; }

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        [StringLength(20)]
        public string estado { get; set; } = default!;

        [Display(Name = "Ruta")]
        [ValidateNever]
        public RutaVuelo ruta { get; set; } = default!;

        [Display(Name = "Frecuencia")]
        [ValidateNever]
        public FrecuenciaVuelo frecuencia { get; set; } = default!;

        [Display(Name = "Aeronave")]
        [ValidateNever]
        public AeronaveVuelo? aeronave { get; set; }

        [Display(Name = "Frecuencia (ruta, día y horario)")]
        [Required(ErrorMessage = "Seleccione una frecuencia.")]
        public int? frecuenciaIdSql { get; set; }

        [Display(Name = "Aeronave")]
        public string? aeronaveId { get; set; }
    }
}
