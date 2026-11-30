using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // Clase base de los controladores que trabajan contra MongoDB.
    // Solo reúne el código repetido de todos ellos (no define acciones ni rutas):
    //  - pasar al ModelState los errores de negocio que devuelven las clases parciales,
    //  - traducir los rechazos de MongoDB a un mensaje entendible,
    //  - comprobar que un id tenga forma de ObjectId antes de consultar.
    public abstract class ControladorMongo : Controller
    {
        // Las reglas de negocio viven en las clases parciales y devuelven ValidationResult;
        // aquí solo se trasladan al ModelState para que las muestre la vista.
        protected void AgregarErrores(IEnumerable<ValidationResult> errores)
        {
            foreach (var error in errores)
            {
                if (error.MemberNames.Any())
                {
                    foreach (var miembro in error.MemberNames)
                    {
                        ModelState.AddModelError(miembro, error.ErrorMessage ?? "Dato no válido.");
                    }
                }
                else
                {
                    ModelState.AddModelError(string.Empty, error.ErrorMessage ?? "Dato no válido.");
                }
            }
        }

        // Traduce los rechazos de MongoDB ($jsonSchema e índices únicos) a un mensaje claro
        // (RT-08: no se exponen detalles internos al usuario).
        protected static string MensajeMongo(MongoWriteException ex, string entidad)
        {
            if (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
                return $"MongoDB rechazó {entidad}: ya existe un documento con la misma clave única.";
            if (ex.WriteError?.Code == 121)
                return $"MongoDB rechazó {entidad}: el documento no cumple el esquema de validación.";
            return $"No se pudo guardar {entidad}. Intente nuevamente.";
        }

        // Los _id de MongoDB son ObjectId: si el id no tiene esa forma, no hace falta consultar
        protected static bool IdValido(string? id) => !string.IsNullOrEmpty(id) && ObjectId.TryParse(id, out _);
    }
}
