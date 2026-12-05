using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using MongoDB.Bson.Serialization.Attributes;
using AerolineaVIP_Core.Data;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Models
{
    [ModelMetadataType(typeof(AeropuertoMetadata))]
    public partial class Aeropuerto
    {
        public void Normalizar()
        {
            codigoIATA = (codigoIATA ?? "").Trim().ToUpperInvariant();
            nombre = (nombre ?? "").Trim();
            localidad = (localidad ?? "").Trim();
        }

        public async Task<bool> CodigoYaExisteAsync(AerolineaMongoContext db, string? idActual) =>
            !string.IsNullOrEmpty(codigoIATA) &&
            await db.Aeropuertos.Find(x => x.codigoIATA == codigoIATA && x._id != idActual).AnyAsync();

        // No se elimina un aeropuerto que ya está usado en una ruta
        public static async Task<bool> EstaEnUsoAsync(AerolineaMongoContext db, string id) =>
            await db.Rutas.Find(r => r.origen.aeropuertoId == id || r.destino.aeropuertoId == id).AnyAsync();

        // Rutas y vuelos guardan una copia resumida del aeropuerto; se actualiza para que no quede desfasada
        public async Task SincronizarResumenesAsync(AerolineaMongoContext db)
        {
            var a = this;

            await db.Rutas.UpdateManyAsync(
                r => r.origen.aeropuertoId == a._id,
                Builders<Ruta>.Update.Combine(
                    Builders<Ruta>.Update.Set(r => r.origen.codigoIATA, a.codigoIATA),
                    Builders<Ruta>.Update.Set(r => r.origen.nombre, a.nombre),
                    Builders<Ruta>.Update.Set(r => r.origen.localidad, a.localidad)));

            await db.Rutas.UpdateManyAsync(
                r => r.destino.aeropuertoId == a._id,
                Builders<Ruta>.Update.Combine(
                    Builders<Ruta>.Update.Set(r => r.destino.codigoIATA, a.codigoIATA),
                    Builders<Ruta>.Update.Set(r => r.destino.nombre, a.nombre),
                    Builders<Ruta>.Update.Set(r => r.destino.localidad, a.localidad)));

            await db.Vuelos.UpdateManyAsync(
                v => v.ruta.origen.aeropuertoId == a._id,
                Builders<Vuelo>.Update.Combine(
                    Builders<Vuelo>.Update.Set(v => v.ruta.origen.codigoIATA, a.codigoIATA),
                    Builders<Vuelo>.Update.Set(v => v.ruta.origen.nombre, a.nombre),
                    Builders<Vuelo>.Update.Set(v => v.ruta.origen.localidad, a.localidad)));

            await db.Vuelos.UpdateManyAsync(
                v => v.ruta.destino.aeropuertoId == a._id,
                Builders<Vuelo>.Update.Combine(
                    Builders<Vuelo>.Update.Set(v => v.ruta.destino.codigoIATA, a.codigoIATA),
                    Builders<Vuelo>.Update.Set(v => v.ruta.destino.nombre, a.nombre),
                    Builders<Vuelo>.Update.Set(v => v.ruta.destino.localidad, a.localidad)));
        }
        [BsonIgnore] public string EstadoTexto => activo ? "Activo" : "Inactivo";
        [BsonIgnore] public string ClaseEstado => activo ? "text-bg-success" : "text-bg-secondary";
    }

    public class AeropuertoMetadata
    {
        [Display(Name = "Código IATA")]
        [Required(ErrorMessage = "El código IATA es obligatorio.")]
        [RegularExpression(@"^[A-Za-z]{3}$", ErrorMessage = "El código IATA debe tener exactamente 3 letras.")]
        public string codigoIATA { get; set; } = default!;

        [Display(Name = "Nombre")]
        [Required(ErrorMessage = "El nombre es obligatorio.")]
        [StringLength(120, MinimumLength = 3, ErrorMessage = "El nombre debe tener entre {2} y {1} caracteres.")]
        public string nombre { get; set; } = default!;

        [Display(Name = "Localidad")]
        [Required(ErrorMessage = "La localidad es obligatoria.")]
        [StringLength(100, MinimumLength = 2, ErrorMessage = "La localidad debe tener entre {2} y {1} caracteres.")]
        public string localidad { get; set; } = default!;

        [Display(Name = "Activo")]
        public bool activo { get; set; }
    }
}
