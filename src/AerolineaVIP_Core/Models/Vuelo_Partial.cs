using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de Vuelo (Guía 2 - Paso 1.3)
    // [ModelMetadataType] une esta clase con VueloMetadata: ASP.NET lee las
    // validaciones de allí como si estuvieran escritas en la entidad.
    // NOTA: en ASP.NET Core se usa ModelMetadataType (no [MetadataType]).
    [ModelMetadataType(typeof(VueloMetadata))]
    public partial class Vuelo
    {
        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        [BsonIgnore]
        public int? frecuenciaIdSql { get; set; }

        [BsonIgnore]
        public string? aeronaveId { get; set; }


        // Clase de apoyo para mostrar el mapa de asientos en Details
        public class AsientoVuelo
        {
            public string Codigo { get; set; } = "";
            public string Ubicacion { get; set; } = "";
            public bool Ocupado { get; set; }
            public string EstadoTexto => Ocupado ? "Ocupado" : "Disponible";
            public string ClaseEstado => Ocupado ? "text-bg-danger" : "text-bg-success";
        }

        // ---------- LÓGICA DE NEGOCIO (cálculos) ----------
        private static readonly string[] Dias = { "", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo" };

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
        public string DiaTexto => frecuencia.diaSemana >= 1 && frecuencia.diaSemana <= 7 ? Dias[frecuencia.diaSemana] : "";

        [BsonIgnore, ValidateNever]
        public string HorarioTexto => Hora(frecuencia.horaSalida) + " - " + Hora(frecuencia.horaLlegada);

        [BsonIgnore, ValidateNever]
        public bool TieneAeronave => aeronave != null;

        [BsonIgnore, ValidateNever]
        public string AeronaveTexto => aeronave == null ? "Sin aeronave asignada" : aeronave.matricula + " · " + aeronave.fabricante + " " + aeronave.modelo;

        [BsonIgnore, ValidateNever]
        public int? Capacidad => aeronave?.capacidadAsientos;

        [BsonIgnore, ValidateNever]
        public int? AsientosDisponibles => aeronave == null ? null : Math.Max(0, aeronave.capacidadAsientos - AsientosOcupados);

        [BsonIgnore, ValidateNever]
        public string DisponibilidadTexto => AsientosDisponibles == null ? "Sin aeronave" : AsientosDisponibles + " de " + Capacidad;

        [BsonIgnore, ValidateNever]
        public string ClaseDisponibilidad => AsientosDisponibles == null ? "text-bg-secondary" : AsientosDisponibles == 0 ? "text-bg-danger" : "text-bg-success";

        private static string Hora(string hora)
        {
            return hora != null && hora.Length >= 5 ? hora.Substring(0, 5) : hora ?? "";
        }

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
                        Codigo = a.codigo,
                        Ubicacion = a.ubicacion,
                        Ocupado = numerosOcupados.Contains(a.numeroAsiento)
                    })
                    .ToList();
        }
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
        public AeronaveVuelo? aeronave { get; set; }

        [Display(Name = "Frecuencia (ruta, día y horario)")]
        [Required(ErrorMessage = "Seleccione una frecuencia.")]
        public int? frecuenciaIdSql { get; set; }

        [Display(Name = "Aeronave")]
        public string? aeronaveId { get; set; }
    }
}
