using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP_Core.Models
{
    // Datos de la "empresa" que emite los comprobantes académicos (pantalla 16).
    // Un solo documento en la colección datosEmisor.
    [BsonIgnoreExtraElements]
    public partial class DatosEmisor
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string _id { get; set; } = default!;
        public int idSql { get; set; }
        public string nombreComercial { get; set; } = default!;
        public string identificacion { get; set; } = default!;
        public string direccion { get; set; } = default!;
        public string? telefono { get; set; }
        public string? correo { get; set; }
        public string leyendaComprobante { get; set; } = default!;
    }
}
