using AerolineaVIP_Core.Data;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    // CLASE PARCIAL de DatosEmisor: no tiene formulario propio en esta entrega (es un solo
    // documento de referencia para imprimir comprobantes), pero sí conserva la lógica de
    // negocio del dato: cómo se obtiene.
    public partial class DatosEmisor
    {
        // Siempre hay un único documento en la colección datosEmisor (seed del Script 2)
        public static async Task<DatosEmisor?> ObtenerAsync(AerolineaMongoContext db) =>
            await db.DatosEmisores.Find(Builders<DatosEmisor>.Filter.Empty).FirstOrDefaultAsync();
    }
}
