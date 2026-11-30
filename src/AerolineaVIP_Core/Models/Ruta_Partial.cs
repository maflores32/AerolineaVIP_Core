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
    // CLASE PARCIAL de Ruta: validaciones (RutaMetadata) y lógica de negocio de la ruta
    // y de sus frecuencias embebidas (días y horarios de operación).
    [ModelMetadataType(typeof(RutaMetadata))]
    public partial class Ruta : IValidatableObject
    {
        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        [BsonIgnore]
        public string? origenId { get; set; }

        [BsonIgnore]
        public string? destinoId { get; set; }

        // ---------- DATOS CALCULADOS PARA LAS VISTAS ----------
        [BsonIgnore, ValidateNever]
        public string RutaTexto => origen.codigoIATA + " → " + destino.codigoIATA;

        [BsonIgnore, ValidateNever]
        public string RutaCompletaTexto => origen.localidad + " (" + origen.codigoIATA + ") → " + destino.localidad + " (" + destino.codigoIATA + ")";

        [BsonIgnore, ValidateNever]
        public string PrecioTexto => "$ " + tarifaReferencial.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public int FrecuenciasActivas => frecuencias.Count(f => f.activa);

        [BsonIgnore, ValidateNever]
        public string EstadoTexto => activa ? "Activa" : "Inactiva";

        [BsonIgnore, ValidateNever]
        public string ClaseEstado => activa ? "text-bg-success" : "text-bg-secondary";

        // ---------- NOMBRES DE DÍA Y HORAS (se reutilizan en Vuelo) ----------
        private static readonly string[] Dias = { "", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo" };

        // 1 = lunes ... 7 = domingo, igual que el campo diaSemana de las frecuencias
        public static string NombreDia(int diaSemana) => diaSemana >= 1 && diaSemana <= 7 ? Dias[diaSemana] : "";

        public static (int Valor, string Nombre)[] DiasSemana =>
            Enumerable.Range(1, 7).Select(d => (d, Dias[d])).ToArray();

        // "09:00:00" se muestra como "09:00"
        public static string Hora(string? hora) => hora != null && hora.Length >= 5 ? hora.Substring(0, 5) : hora ?? "";

        // Texto de una frecuencia para las listas desplegables y las tablas
        public string DescribirFrecuencia(FrecuenciaRuta f) =>
            RutaTexto + " · " + NombreDia(f.diaSemana) + " · " + Hora(f.horaSalida) + " - " + Hora(f.horaLlegada)
            + (f.activa && activa ? "" : " (inactiva)");

        // ---------- VALIDACIÓN DEL FORMULARIO ----------
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (string.IsNullOrWhiteSpace(origenId))
                yield return new ValidationResult("Seleccione el aeropuerto de origen.", new[] { nameof(origenId) });

            if (string.IsNullOrWhiteSpace(destinoId))
                yield return new ValidationResult("Seleccione el aeropuerto de destino.", new[] { nameof(destinoId) });

            if (!string.IsNullOrWhiteSpace(origenId) && origenId == destinoId)
                yield return new ValidationResult("El origen y el destino deben ser distintos.", new[] { nameof(destinoId) });
        }

        // ---------- LÓGICA DE NEGOCIO: ARMADO DEL DOCUMENTO ----------

        // Valida las reglas de la ruta y devuelve el documento con los aeropuertos EMBEBIDOS.
        // Las frecuencias se conservan: se administran aparte desde el detalle de la ruta.
        public static async Task<(Ruta? Ruta, List<ValidationResult> Errores)> ArmarAsync(
            AerolineaMongoContext db, Ruta form, Ruta? original)
        {
            var errores = new List<ValidationResult>();

            var origenElegido = await BuscarAeropuertoAsync(db, form.origenId);
            if (origenElegido == null)
                errores.Add(new ValidationResult("Seleccione un aeropuerto de origen válido.", new[] { nameof(origenId) }));
            else if (!origenElegido.activo)
                errores.Add(new ValidationResult("El aeropuerto de origen está inactivo.", new[] { nameof(origenId) }));

            var destinoElegido = await BuscarAeropuertoAsync(db, form.destinoId);
            if (destinoElegido == null)
                errores.Add(new ValidationResult("Seleccione un aeropuerto de destino válido.", new[] { nameof(destinoId) }));
            else if (!destinoElegido.activo)
                errores.Add(new ValidationResult("El aeropuerto de destino está inactivo.", new[] { nameof(destinoId) }));

            if (origenElegido != null && destinoElegido != null)
            {
                // No se repite la misma ruta (mismo origen y mismo destino)
                var filtro = Builders<Ruta>.Filter.Eq(r => r.origen.aeropuertoId, origenElegido._id)
                           & Builders<Ruta>.Filter.Eq(r => r.destino.aeropuertoId, destinoElegido._id);
                if (original != null)
                {
                    filtro &= Builders<Ruta>.Filter.Ne(r => r._id, original._id);
                }
                if (await db.Rutas.Find(filtro).AnyAsync())
                {
                    errores.Add(new ValidationResult("Ya existe una ruta con ese origen y destino.", new[] { nameof(destinoId) }));
                }
            }

            // Una ruta con vuelos programados no puede cambiar de origen ni de destino
            if (original != null && origenElegido != null && destinoElegido != null)
            {
                bool cambiaRuta = original.origen.aeropuertoId != origenElegido._id
                               || original.destino.aeropuertoId != destinoElegido._id;
                if (cambiaRuta && await TieneVuelosAsync(db, original._id))
                {
                    errores.Add(new ValidationResult(
                        "La ruta ya tiene vuelos programados: no se puede cambiar su origen ni su destino.",
                        new[] { string.Empty }));
                }
            }

            if (errores.Count > 0 || origenElegido == null || destinoElegido == null)
            {
                return (null, errores);
            }

            var ruta = new Ruta
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0, // en Create se asigna antes de insertar
                origen = Resumir(origenElegido),
                destino = Resumir(destinoElegido),
                tarifaReferencial = form.tarifaReferencial,
                activa = form.activa,
                frecuencias = original?.frecuencias ?? new List<FrecuenciaRuta>()
            };

            return (ruta, errores);
        }

        private static async Task<Aeropuerto?> BuscarAeropuertoAsync(AerolineaMongoContext db, string? id)
        {
            if (string.IsNullOrWhiteSpace(id) || !ObjectId.TryParse(id, out _)) return null;
            return await db.Aeropuertos.Find(a => a._id == id).FirstOrDefaultAsync();
        }

        // Copia (embebe) los datos del aeropuerto dentro de la ruta
        private static AeropuertoResumen Resumir(Aeropuerto a) => new()
        {
            aeropuertoId = a._id,
            codigoIATA = a.codigoIATA,
            nombre = a.nombre,
            localidad = a.localidad
        };

        // ---------- LÓGICA DE NEGOCIO: FRECUENCIAS EMBEBIDAS ----------

        // Agrega una frecuencia validando día, horario y solapes con las demás frecuencias de la ruta
        public List<ValidationResult> AgregarFrecuencia(int diaSemana, string? horaSalida, string? horaLlegada, int idSql)
        {
            var errores = new List<ValidationResult>();

            if (diaSemana < 1 || diaSemana > 7)
                errores.Add(new ValidationResult("El día de la semana debe estar entre 1 (lunes) y 7 (domingo).", new[] { "diaSemana" }));

            if (!TimeSpan.TryParse(horaSalida, CultureInfo.InvariantCulture, out var salida))
                errores.Add(new ValidationResult("La hora de salida debe tener formato HH:mm.", new[] { "horaSalida" }));

            if (!TimeSpan.TryParse(horaLlegada, CultureInfo.InvariantCulture, out var llegada))
                errores.Add(new ValidationResult("La hora de llegada debe tener formato HH:mm.", new[] { "horaLlegada" }));

            if (errores.Count > 0) return errores;

            if (llegada <= salida)
            {
                errores.Add(new ValidationResult("La hora de llegada debe ser posterior a la de salida.", new[] { "horaLlegada" }));
                return errores;
            }

            bool solapa = frecuencias.Any(f => f.diaSemana == diaSemana
                && salida < TimeSpan.Parse(f.horaLlegada, CultureInfo.InvariantCulture)
                && TimeSpan.Parse(f.horaSalida, CultureInfo.InvariantCulture) < llegada);
            if (solapa)
            {
                errores.Add(new ValidationResult(
                    $"Ya existe una frecuencia de esta ruta el {NombreDia(diaSemana)} en ese horario.", new[] { "horaSalida" }));
                return errores;
            }

            frecuencias.Add(new FrecuenciaRuta
            {
                idSql = idSql,
                diaSemana = diaSemana,
                horaSalida = salida.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
                horaLlegada = llegada.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture),
                activa = true
            });

            return errores;
        }

        public bool QuitarFrecuencia(int idSql) => frecuencias.RemoveAll(f => f.idSql == idSql) > 0;

        public bool CambiarEstadoFrecuencia(int idSql, bool activa)
        {
            var frecuencia = frecuencias.FirstOrDefault(f => f.idSql == idSql);
            if (frecuencia == null) return false;
            frecuencia.activa = activa;
            return true;
        }

        // Las frecuencias se numeran de forma global: el siguiente idSql es el mayor de todas las rutas + 1
        public static async Task<int> SiguienteFrecuenciaIdSqlAsync(AerolineaMongoContext db)
        {
            var rutas = await db.Rutas.Find(Builders<Ruta>.Filter.Empty).ToListAsync();
            var maximo = rutas.SelectMany(r => r.frecuencias).Select(f => f.idSql).DefaultIfEmpty(0).Max();
            return maximo + 1;
        }

        // ---------- LÓGICA DE NEGOCIO: DESTINOS Y REFERENCIAS ----------

        // Destinos alcanzables desde un origen por rutas activas (buscador de la pantalla 1)
        public static async Task<List<AeropuertoResumen>> ObtenerDestinosAsync(AerolineaMongoContext db, string? origenIATA)
        {
            if (string.IsNullOrWhiteSpace(origenIATA)) return new List<AeropuertoResumen>();

            var codigo = origenIATA.Trim().ToUpperInvariant();
            var rutas = await db.Rutas.Find(r => r.activa && r.origen.codigoIATA == codigo).ToListAsync();
            var activos = (await db.Aeropuertos.Find(a => a.activo).Project(a => a.codigoIATA).ToListAsync()).ToHashSet();

            return rutas
                .Select(r => r.destino)
                .Where(d => activos.Contains(d.codigoIATA))
                .GroupBy(d => d.codigoIATA).Select(g => g.First())
                .OrderBy(d => d.localidad)
                .ToList();
        }

        // Mongo no tiene claves foráneas: antes de eliminar se revisan los vuelos de la ruta
        public static async Task<bool> TieneVuelosAsync(AerolineaMongoContext db, string rutaId) =>
            await db.Vuelos.Find(v => v.ruta.rutaId == rutaId).AnyAsync();

        // Una frecuencia en uso es la que ya tiene vuelos programados
        public static async Task<bool> FrecuenciaEnUsoAsync(AerolineaMongoContext db, int frecuenciaIdSql) =>
            await db.Vuelos.Find(v => v.frecuencia.idSql == frecuenciaIdSql).AnyAsync();
    }

    public class RutaMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Aeropuerto de origen")]
        [ValidateNever]
        public AeropuertoResumen origen { get; set; } = default!;

        [Display(Name = "Aeropuerto de destino")]
        [ValidateNever]
        public AeropuertoResumen destino { get; set; } = default!;

        [Display(Name = "Frecuencias")]
        [ValidateNever]
        public List<FrecuenciaRuta> frecuencias { get; set; } = new();

        [Display(Name = "Tarifa referencial (USD)")]
        [Required(ErrorMessage = "La tarifa es obligatoria.")]
        [Range(typeof(decimal), "0.01", "10000", ErrorMessage = "La tarifa debe estar entre {1} y {2}.")]
        [DataType(DataType.Currency)]
        public decimal tarifaReferencial { get; set; }

        [Display(Name = "Ruta activa")]
        public bool activa { get; set; }

        [Display(Name = "Aeropuerto de origen")]
        [Required(ErrorMessage = "Seleccione el aeropuerto de origen.")]
        public string? origenId { get; set; }

        [Display(Name = "Aeropuerto de destino")]
        [Required(ErrorMessage = "Seleccione el aeropuerto de destino.")]
        public string? destinoId { get; set; }
    }
}
