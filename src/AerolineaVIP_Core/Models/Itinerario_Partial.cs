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
    // CLASE PARCIAL de Itinerario: validaciones (ItinerarioMetadata) y lógica de negocio del
    // itinerario y de sus tramos embebidos (los vuelos que lo componen, en orden).
    [ModelMetadataType(typeof(ItinerarioMetadata))]
    public partial class Itinerario : IValidatableObject
    {
        public const int MaximoTramos = 10;

        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        // Vuelos elegidos, en el orden en que se viajan
        [BsonIgnore]
        public List<string> vuelosSeleccionados { get; set; } = new();

        // ---------- DATOS CALCULADOS PARA LAS VISTAS ----------
        [BsonIgnore, ValidateNever]
        public int NumeroTramos => tramos?.Count ?? 0;

        [BsonIgnore, ValidateNever]
        public bool EstaActivo => estado == "ACTIVO";

        [BsonIgnore, ValidateNever]
        public string ClaseEstado => EstaActivo ? "text-bg-success" : "text-bg-secondary";

        // Vuelos del itinerario, ya ordenados por tramo (los carga CargarVuelosAsync)
        [BsonIgnore, ValidateNever]
        public List<Vuelo> VuelosDelItinerario { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public string RecorridoTexto => VuelosDelItinerario.Count == 0
            ? "—"
            : string.Join(" · ", VuelosDelItinerario.Select(v => v.RutaTexto));

        [BsonIgnore, ValidateNever]
        public decimal TarifaTotal => VuelosDelItinerario.Sum(v => v.ruta.tarifaReferencial);

        // Copia los vuelos de los tramos a los campos del formulario (para Edit)
        public void LlenarFormulario() =>
            vuelosSeleccionados = (tramos ?? new List<TramoItinerario>())
                .OrderBy(t => t.orden)
                .Select(t => t.vueloId)
                .ToList();

        // ---------- VALIDACIÓN DEL FORMULARIO ----------
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var elegidos = (vuelosSeleccionados ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();

            if (elegidos.Count == 0)
                yield return new ValidationResult("El itinerario debe tener al menos un tramo.", new[] { nameof(vuelosSeleccionados) });

            if (elegidos.Count > MaximoTramos)
                yield return new ValidationResult($"El itinerario no puede tener más de {MaximoTramos} tramos.", new[] { nameof(vuelosSeleccionados) });

            if (elegidos.Distinct().Count() != elegidos.Count)
                yield return new ValidationResult("No se puede repetir el mismo vuelo en dos tramos.", new[] { nameof(vuelosSeleccionados) });
        }

        // ---------- LÓGICA DE NEGOCIO: ARMADO DEL DOCUMENTO ----------

        // Valida las reglas del itinerario y devuelve el documento con los tramos EMBEBIDOS
        public static async Task<(Itinerario? Itinerario, List<ValidationResult> Errores)> ArmarAsync(
            AerolineaMongoContext db, Itinerario form, Itinerario? original)
        {
            var errores = new List<ValidationResult>();
            var referencia = (form.referencia ?? "").Trim().ToUpperInvariant();

            // 1. Referencia única (además hay un índice único en MongoDB)
            var filtroReferencia = Builders<Itinerario>.Filter.Eq(i => i.referencia, referencia);
            if (original != null)
            {
                filtroReferencia &= Builders<Itinerario>.Filter.Ne(i => i._id, original._id);
            }
            if (await db.Itinerarios.Find(filtroReferencia).AnyAsync())
            {
                errores.Add(new ValidationResult("Ya existe un itinerario con esa referencia.", new[] { nameof(referencia) }));
            }

            // 2. El estado debe existir en el catálogo
            var estadoValido = await db.Catalogos
                .Find(c => c.tipo == "EstadoItinerario" && c.codigo == form.estado)
                .AnyAsync();
            if (!estadoValido)
            {
                errores.Add(new ValidationResult("Seleccione un estado válido.", new[] { nameof(estado) }));
            }

            // 3. Los vuelos elegidos deben existir
            var elegidos = (form.vuelosSeleccionados ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToList();

            var vuelos = await db.Vuelos
                .Find(Builders<Vuelo>.Filter.In(v => v._id, elegidos))
                .ToListAsync();

            if (vuelos.Count != elegidos.Count)
            {
                errores.Add(new ValidationResult("Alguno de los vuelos elegidos ya no existe.", new[] { nameof(vuelosSeleccionados) }));
            }

            // 4. Los tramos deben encadenarse: el destino de uno es el origen del siguiente
            if (vuelos.Count == elegidos.Count && elegidos.Count > 1)
            {
                var enOrden = elegidos.Select(id => vuelos.First(v => v._id == id)).ToList();
                for (int i = 1; i < enOrden.Count; i++)
                {
                    if (enOrden[i - 1].ruta.destino.codigoIATA != enOrden[i].ruta.origen.codigoIATA)
                    {
                        errores.Add(new ValidationResult(
                            $"El tramo {i + 1} no enlaza: el vuelo anterior llega a {enOrden[i - 1].ruta.destino.codigoIATA} "
                            + $"y este sale de {enOrden[i].ruta.origen.codigoIATA}.",
                            new[] { nameof(vuelosSeleccionados) }));
                        break;
                    }

                    if (enOrden[i].fechaOperacion < enOrden[i - 1].fechaOperacion)
                    {
                        errores.Add(new ValidationResult(
                            $"El tramo {i + 1} tiene una fecha anterior al tramo {i}.", new[] { nameof(vuelosSeleccionados) }));
                        break;
                    }

                    // DP-10: cuando la escala es el mismo día, deben quedar al menos 45 minutos entre
                    // la llegada del tramo anterior y la salida del siguiente (tiempo mínimo de conexión).
                    if (enOrden[i].fechaOperacion == enOrden[i - 1].fechaOperacion)
                    {
                        var llegadaAnterior = TimeSpan.Parse(enOrden[i - 1].frecuencia.horaLlegada, CultureInfo.InvariantCulture);
                        var salidaSiguiente = TimeSpan.Parse(enOrden[i].frecuencia.horaSalida, CultureInfo.InvariantCulture);
                        if (salidaSiguiente < llegadaAnterior + TimeSpan.FromMinutes(45))
                        {
                            errores.Add(new ValidationResult(
                                $"El tramo {i + 1} sale a las {Ruta.Hora(enOrden[i].frecuencia.horaSalida)}, pero el tramo {i} llega a las " +
                                $"{Ruta.Hora(enOrden[i - 1].frecuencia.horaLlegada)}: no quedan los 45 minutos mínimos de conexión.",
                                new[] { nameof(vuelosSeleccionados) }));
                            break;
                        }
                    }
                }
            }

            // 5. Un itinerario activo no puede quedarse sin tramos (regla 3 ya cubre el mínimo)
            if (errores.Count > 0)
            {
                return (null, errores);
            }

            // 6. Los tramos se numeran de forma global: el siguiente idSql es el mayor de todos + 1
            int siguienteTramo = await SiguienteTramoIdSqlAsync(db);
            var tramosNuevos = new List<TramoItinerario>();
            for (int i = 0; i < elegidos.Count; i++)
            {
                // Si el vuelo ya estaba en el itinerario se conserva el idSql de su tramo
                var tramoOriginal = original?.tramos.FirstOrDefault(t => t.vueloId == elegidos[i]);
                tramosNuevos.Add(new TramoItinerario
                {
                    idSql = tramoOriginal?.idSql ?? siguienteTramo++,
                    orden = i + 1,
                    vueloId = elegidos[i]
                });
            }

            var itinerario = new Itinerario
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0, // en Create se asigna antes de insertar
                referencia = referencia,
                nombre = (form.nombre ?? "").Trim(),
                estado = form.estado,
                tramos = tramosNuevos
            };

            return (itinerario, errores);
        }

        private static async Task<int> SiguienteTramoIdSqlAsync(AerolineaMongoContext db)
        {
            var itinerarios = await db.Itinerarios.Find(Builders<Itinerario>.Filter.Empty).ToListAsync();
            var maximo = itinerarios.SelectMany(i => i.tramos).Select(t => t.idSql).DefaultIfEmpty(0).Max();
            return maximo + 1;
        }

        // ---------- LÓGICA DE NEGOCIO: VUELOS DEL ITINERARIO ----------

        // Carga de MongoDB los vuelos de los tramos, en el orden del itinerario
        public async Task CargarVuelosAsync(AerolineaMongoContext db)
        {
            var ids = (tramos ?? new List<TramoItinerario>()).OrderBy(t => t.orden).Select(t => t.vueloId).ToList();
            if (ids.Count == 0)
            {
                VuelosDelItinerario = new List<Vuelo>();
                return;
            }

            var vuelos = await db.Vuelos
                .Find(Builders<Vuelo>.Filter.In(v => v._id, ids))
                .ToListAsync();

            VuelosDelItinerario = ids
                .Select(id => vuelos.FirstOrDefault(v => v._id == id))
                .Where(v => v != null)
                .Select(v => v!)
                .ToList();
        }

        // Carga los vuelos de varios itinerarios con una sola consulta (para la lista)
        public static async Task CargarVuelosAsync(AerolineaMongoContext db, List<Itinerario> itinerarios)
        {
            var ids = itinerarios.SelectMany(i => i.tramos).Select(t => t.vueloId).Distinct().ToList();
            if (ids.Count == 0) return;

            var vuelos = await db.Vuelos
                .Find(Builders<Vuelo>.Filter.In(v => v._id, ids))
                .ToListAsync();

            foreach (var itinerario in itinerarios)
            {
                itinerario.VuelosDelItinerario = itinerario.tramos
                    .OrderBy(t => t.orden)
                    .Select(t => vuelos.FirstOrDefault(v => v._id == t.vueloId))
                    .Where(v => v != null)
                    .Select(v => v!)
                    .ToList();
            }
        }
    }

    public class ItinerarioMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Referencia")]
        [Required(ErrorMessage = "La referencia es obligatoria.")]
        [StringLength(20, MinimumLength = 3, ErrorMessage = "La referencia debe tener entre {2} y {1} caracteres.")]
        public string referencia { get; set; } = default!;

        [Display(Name = "Nombre")]
        [Required(ErrorMessage = "El nombre es obligatorio.")]
        [StringLength(100, MinimumLength = 3, ErrorMessage = "El nombre debe tener entre {2} y {1} caracteres.")]
        public string nombre { get; set; } = default!;

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        [StringLength(20)]
        public string estado { get; set; } = default!;

        [Display(Name = "Tramos")]
        [ValidateNever]
        public List<TramoItinerario> tramos { get; set; } = new();

        [Display(Name = "Vuelos del itinerario")]
        public List<string> vuelosSeleccionados { get; set; } = new();
    }
}
