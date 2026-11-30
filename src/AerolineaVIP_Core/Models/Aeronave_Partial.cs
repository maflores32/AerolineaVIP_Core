using System.ComponentModel.DataAnnotations;
using AerolineaVIP_Core.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de Aeronave: validaciones (AeronaveMetadata) y lógica de negocio de la
    // aeronave y de sus asientos embebidos (se generan a partir de la capacidad del modelo).
    [ModelMetadataType(typeof(AeronaveMetadata))]
    public partial class Aeronave : IValidatableObject
    {
        // Capacidad máxima de la cabina ejecutiva (RN: siete asientos por vuelo)
        public const int CapacidadMaxima = 7;

        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        [BsonIgnore]
        public string? modeloFabricante { get; set; }

        [BsonIgnore]
        public string? modeloNombre { get; set; }

        [BsonIgnore]
        public int? modeloCapacidad { get; set; }

        // ---------- DATOS CALCULADOS PARA LAS VISTAS ----------
        [BsonIgnore, ValidateNever]
        public string ModeloTexto => modelo == null ? "—" : modelo.fabricante + " " + modelo.nombre;

        [BsonIgnore, ValidateNever]
        public int Capacidad => modelo?.capacidadAsientos ?? 0;

        [BsonIgnore, ValidateNever]
        public int TotalAsientos => asientos?.Count ?? 0;

        [BsonIgnore, ValidateNever]
        public bool EstaDisponible => estado == "DISPONIBLE";

        [BsonIgnore, ValidateNever]
        public string ClaseEstado => EstaDisponible ? "text-bg-success" : "text-bg-secondary";

        [BsonIgnore, ValidateNever]
        public string AsientosTexto => asientos == null ? "" : string.Join(", ", asientos.OrderBy(a => a.numeroAsiento).Select(a => a.codigo));

        // Copia los datos del modelo a los campos del formulario (para Edit)
        public void LlenarFormulario()
        {
            modeloFabricante = modelo?.fabricante;
            modeloNombre = modelo?.nombre;
            modeloCapacidad = modelo?.capacidadAsientos;
        }

        // ---------- VALIDACIÓN DEL FORMULARIO ----------
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (modeloCapacidad.HasValue && asientos != null && asientos.Count > 0
                && asientos.Count != modeloCapacidad.Value)
                yield return new ValidationResult("La cantidad de asientos no coincide con la capacidad del modelo.", new[] { nameof(asientos) });

            if (asientos != null && asientos.Select(a => a.numeroAsiento).Distinct().Count() != asientos.Count)
                yield return new ValidationResult("Hay números de asiento repetidos.", new[] { nameof(asientos) });
        }

        // ---------- LÓGICA DE NEGOCIO: ARMADO DEL DOCUMENTO ----------

        // Valida las reglas de la aeronave y devuelve el documento con el modelo y los asientos EMBEBIDOS
        public static async Task<(Aeronave? Aeronave, List<ValidationResult> Errores)> ArmarAsync(
            AerolineaMongoContext db, Aeronave form, Aeronave? original)
        {
            var errores = new List<ValidationResult>();
            var matricula = (form.matricula ?? "").Trim().ToUpperInvariant();
            int capacidad = form.modeloCapacidad ?? 0;

            // 1. Matrícula única (además hay un índice único en MongoDB)
            var filtroMatricula = Builders<Aeronave>.Filter.Eq(a => a.matricula, matricula);
            if (original != null)
            {
                filtroMatricula &= Builders<Aeronave>.Filter.Ne(a => a._id, original._id);
            }
            if (await db.Aeronaves.Find(filtroMatricula).AnyAsync())
            {
                errores.Add(new ValidationResult("Ya existe una aeronave con esa matrícula.", new[] { nameof(matricula) }));
            }

            // 2. El estado debe existir en el catálogo
            var estadoValido = await db.Catalogos
                .Find(c => c.tipo == "EstadoAeronave" && c.codigo == form.estado)
                .AnyAsync();
            if (!estadoValido)
            {
                errores.Add(new ValidationResult("Seleccione un estado válido.", new[] { nameof(estado) }));
            }

            // 3. Una aeronave con asientos vendidos no cambia su capacidad
            if (original != null && original.Capacidad != capacidad && await TieneAsientosVendidosAsync(db, original._id))
            {
                errores.Add(new ValidationResult(
                    "La aeronave ya tiene asientos vendidos en sus vuelos: no se puede cambiar la capacidad del modelo.",
                    new[] { nameof(modeloCapacidad) }));
            }

            if (errores.Count > 0)
            {
                return (null, errores);
            }

            // 4. El modelo se reutiliza si ya existe otro con el mismo fabricante y nombre
            var fabricante = (form.modeloFabricante ?? "").Trim();
            var nombreModelo = (form.modeloNombre ?? "").Trim();
            int modeloIdSql = await SiguienteModeloIdSqlAsync(db, fabricante, nombreModelo);

            var aeronave = new Aeronave
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0, // en Create se asigna antes de insertar
                matricula = matricula,
                estado = form.estado,
                modelo = new ModeloAeronave
                {
                    idSql = modeloIdSql,
                    fabricante = fabricante,
                    nombre = nombreModelo,
                    capacidadAsientos = capacidad
                },
                // Si la capacidad no cambió se conservan los asientos originales
                asientos = original != null && original.Capacidad == capacidad && original.asientos.Count == capacidad
                    ? original.asientos
                    : GenerarAsientos(capacidad)
            };

            return (aeronave, errores);
        }

        // Distribución de la cabina: el asiento 1 va solo a la derecha (junto a la cabina de mando)
        // y a partir de la fila 2 se ocupan los dos lados (derecho e izquierdo).
        public static List<AsientoAeronave> GenerarAsientos(int capacidad)
        {
            var lista = new List<AsientoAeronave>();

            for (int numero = 1; numero <= capacidad; numero++)
            {
                int fila = numero == 1 ? 1 : numero / 2 + 1;
                string lado = numero == 1 ? "D" : (numero % 2 == 0 ? "D" : "I");
                string ladoTexto = lado == "D" ? "derecho" : "izquierdo";

                lista.Add(new AsientoAeronave
                {
                    numeroAsiento = numero,
                    codigo = fila + lado,
                    fila = fila,
                    lado = lado,
                    ubicacion = $"Fila {fila}, lado {ladoTexto}, ventanilla"
                });
            }

            return lista;
        }

        // Reutiliza el idSql del modelo si ya existe; si no, toma el siguiente número libre
        private static async Task<int> SiguienteModeloIdSqlAsync(AerolineaMongoContext db, string fabricante, string nombre)
        {
            var todas = await db.Aeronaves.Find(Builders<Aeronave>.Filter.Empty).ToListAsync();

            var existente = todas.FirstOrDefault(a => a.modelo != null
                && a.modelo.fabricante == fabricante && a.modelo.nombre == nombre);
            if (existente != null) return existente.modelo.idSql;

            return todas.Select(a => a.modelo?.idSql ?? 0).DefaultIfEmpty(0).Max() + 1;
        }

        // ---------- LÓGICA DE NEGOCIO: REFERENCIAS ----------

        // Mongo no tiene claves foráneas: antes de eliminar se revisan los vuelos de la aeronave
        public static async Task<bool> TieneVuelosAsync(AerolineaMongoContext db, string aeronaveId) =>
            await db.Vuelos.Find(v => v.aeronave!.aeronaveId == aeronaveId).AnyAsync();

        // Asientos ya vendidos o reservados en cualquier vuelo de esta aeronave
        public static async Task<bool> TieneAsientosVendidosAsync(AerolineaMongoContext db, string aeronaveId)
        {
            var vuelos = await db.Vuelos
                .Find(v => v.aeronave!.aeronaveId == aeronaveId)
                .Project(v => v._id)
                .ToListAsync();

            if (vuelos.Count == 0) return false;

            var asignaciones = await db.ObtenerAsignacionesQueOcupanAsync(
                Builders<Asignacion>.Filter.In(a => a.vueloId, vuelos));

            return asignaciones.Count > 0;
        }
    }

    public class AeronaveMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Matrícula")]
        [Required(ErrorMessage = "La matrícula es obligatoria.")]
        [RegularExpression(@"^[A-Za-z0-9\-]{3,10}$", ErrorMessage = "La matrícula debe tener de 3 a 10 caracteres (letras, números o guion).")]
        public string matricula { get; set; } = default!;

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        [StringLength(20, ErrorMessage = "El estado no puede superar {1} caracteres.")]
        public string estado { get; set; } = default!;

        [Display(Name = "Modelo")]
        [ValidateNever]
        public ModeloAeronave modelo { get; set; } = default!;

        [Display(Name = "Asientos")]
        [ValidateNever]
        public List<AsientoAeronave> asientos { get; set; } = new();

        [Display(Name = "Fabricante")]
        [Required(ErrorMessage = "El fabricante es obligatorio.")]
        [StringLength(60, MinimumLength = 2, ErrorMessage = "El fabricante debe tener entre {2} y {1} caracteres.")]
        public string? modeloFabricante { get; set; }

        [Display(Name = "Modelo de aeronave")]
        [Required(ErrorMessage = "El nombre del modelo es obligatorio.")]
        [StringLength(60, MinimumLength = 2, ErrorMessage = "El modelo debe tener entre {2} y {1} caracteres.")]
        public string? modeloNombre { get; set; }

        [Display(Name = "Capacidad de asientos")]
        [Required(ErrorMessage = "La capacidad es obligatoria.")]
        [Range(1, Aeronave.CapacidadMaxima, ErrorMessage = "La capacidad debe estar entre {1} y {2} asientos.")]
        public int? modeloCapacidad { get; set; }
    }
}
