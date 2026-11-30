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
    // CLASE PARCIAL de Pasajero: validaciones (PasajeroMetadata), validación de la cédula
    // ecuatoriana y lógica de negocio del pasajero (historial de viajes).
    [ModelMetadataType(typeof(PasajeroMetadata))]
    public partial class Pasajero : IValidatableObject
    {
        public const string DocumentoCedula = "CEDULA";
        public const int LongitudCedula = 10;

        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        [BsonIgnore]
        public string? tipoDocumentoCodigo { get; set; }

        // Fila del historial de viajes del pasajero
        public class ViajePasajero
        {
            public string VueloId { get; set; } = "";
            public DateTime Fecha { get; set; }
            public string FechaTexto { get; set; } = "";
            public string Ruta { get; set; } = "";
            public int Asiento { get; set; }
            public string ImporteTexto { get; set; } = "";
            public string Estado { get; set; } = "";
        }

        // ---------- DATOS CALCULADOS PARA LAS VISTAS ----------
        [BsonIgnore, ValidateNever]
        public List<ViajePasajero> Viajes { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public string NombreCompleto => nombres + " " + apellidos;

        [BsonIgnore, ValidateNever]
        public string DocumentoTexto => (tipoDocumento?.descripcion ?? "Documento") + ": " + numeroDocumento;

        [BsonIgnore, ValidateNever]
        public string FechaNacimientoTexto => fechaNacimiento == null
            ? "No registrada"
            : fechaNacimiento.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string EdadTexto => CalcularEdad() == null ? "—" : CalcularEdad() + " años";

        [BsonIgnore, ValidateNever]
        public string CorreoTexto => string.IsNullOrWhiteSpace(correo) ? "—" : correo;

        [BsonIgnore, ValidateNever]
        public string TelefonoTexto => string.IsNullOrWhiteSpace(telefono) ? "—" : telefono;

        [BsonIgnore, ValidateNever]
        public string RegistroTexto => fechaRegistro.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        // Copia el tipo de documento al campo del formulario (para Edit)
        public void LlenarFormulario() => tipoDocumentoCodigo = tipoDocumento?.codigo;

        private int? CalcularEdad()
        {
            if (fechaNacimiento == null) return null;
            var hoy = DateTime.Today;
            var edad = hoy.Year - fechaNacimiento.Value.Year;
            if (fechaNacimiento.Value.Date > hoy.AddYears(-edad)) edad--;
            return edad;
        }

        // ---------- VALIDACIÓN DEL FORMULARIO ----------
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (string.IsNullOrWhiteSpace(tipoDocumentoCodigo))
                yield return new ValidationResult("Seleccione el tipo de documento.", new[] { nameof(tipoDocumentoCodigo) });

            // La cédula ecuatoriana se valida con el algoritmo módulo 10
            if (tipoDocumentoCodigo == DocumentoCedula)
            {
                var errorCedula = ValidarCedulaEcuatoriana(numeroDocumento?.Trim());
                if (errorCedula != null)
                    yield return new ValidationResult(errorCedula, new[] { nameof(numeroDocumento) });
            }

            if (fechaNacimiento != null && fechaNacimiento.Value.Date > DateTime.Today)
                yield return new ValidationResult("La fecha de nacimiento no puede ser futura.", new[] { nameof(fechaNacimiento) });

            if (fechaNacimiento != null && fechaNacimiento.Value.Year < 1900)
                yield return new ValidationResult("La fecha de nacimiento no es válida.", new[] { nameof(fechaNacimiento) });
        }

        // ---------- REGLA DE NEGOCIO: CÉDULA DE IDENTIDAD ECUATORIANA ----------
        //  1. Exactamente 10 dígitos numéricos.
        //  2. Dos primeros dígitos = provincia (01 a 24) o 30 (ecuatorianos registrados en el exterior).
        //  3. El tercer dígito es menor que 6 (personas naturales).
        //  4. Dígito verificador (módulo 10): coeficientes 2,1,2,1,2,1,2,1,2 sobre los 9 primeros dígitos;
        //     si el producto supera 9 se le resta 9; verificador = (10 - suma % 10) % 10.
        // Devuelve null si la cédula es válida; si no, el mensaje de error para el usuario.
        public static string? ValidarCedulaEcuatoriana(string? cedula)
        {
            if (string.IsNullOrWhiteSpace(cedula) || cedula.Length != LongitudCedula || !cedula.All(char.IsAsciiDigit))
                return "La cédula debe tener exactamente 10 dígitos numéricos.";

            int provincia = (cedula[0] - '0') * 10 + (cedula[1] - '0');
            if (!((provincia >= 1 && provincia <= 24) || provincia == 30))
                return "La cédula no es válida: el código de provincia (dos primeros dígitos) es incorrecto.";

            if (cedula[2] - '0' >= 6)
                return "La cédula no es válida: el tercer dígito debe ser menor que 6.";

            int suma = 0;
            for (int i = 0; i < 9; i++)
            {
                int producto = (cedula[i] - '0') * (i % 2 == 0 ? 2 : 1);
                if (producto > 9) producto -= 9;
                suma += producto;
            }

            if ((10 - suma % 10) % 10 != cedula[9] - '0')
                return "La cédula no es válida: el dígito verificador no coincide.";

            return null;
        }

        public static bool CedulaEsValida(string? cedula) => ValidarCedulaEcuatoriana(cedula) == null;

        // ---------- LÓGICA DE NEGOCIO: ARMADO DEL DOCUMENTO ----------

        // Valida las reglas del pasajero y devuelve el documento con el tipo de documento EMBEBIDO
        public static async Task<(Pasajero? Pasajero, List<ValidationResult> Errores)> ArmarAsync(
            AerolineaMongoContext db, Pasajero form, Pasajero? original)
        {
            var errores = new List<ValidationResult>();
            var numero = (form.numeroDocumento ?? "").Trim().ToUpperInvariant();

            // 1. El tipo de documento debe existir en el catálogo
            var tipo = await db.Catalogos
                .Find(c => c.tipo == "TipoDocumentoIdentidad" && c.codigo == form.tipoDocumentoCodigo)
                .FirstOrDefaultAsync();
            if (tipo == null)
            {
                errores.Add(new ValidationResult("Seleccione un tipo de documento válido.", new[] { nameof(tipoDocumentoCodigo) }));
            }

            // 2. No se repite el mismo documento (hay un índice único en MongoDB)
            if (tipo != null)
            {
                var filtro = Builders<Pasajero>.Filter.Eq(p => p.tipoDocumento.codigo, tipo.codigo)
                           & Builders<Pasajero>.Filter.Eq(p => p.numeroDocumento, numero);
                if (original != null)
                {
                    filtro &= Builders<Pasajero>.Filter.Ne(p => p._id, original._id);
                }
                if (await db.Pasajeros.Find(filtro).AnyAsync())
                {
                    errores.Add(new ValidationResult("Ya existe un pasajero con ese documento.", new[] { nameof(numeroDocumento) }));
                }
            }

            // 3. Un pasajero con viajes registrados no puede cambiar de documento
            if (original != null && tipo != null
                && (original.tipoDocumento.codigo != tipo.codigo || original.numeroDocumento != numero)
                && await TieneViajesAsync(db, original._id))
            {
                errores.Add(new ValidationResult(
                    "El pasajero ya tiene viajes registrados: no se puede cambiar su documento de identidad.",
                    new[] { string.Empty }));
            }

            if (errores.Count > 0 || tipo == null)
            {
                return (null, errores);
            }

            var pasajero = new Pasajero
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0, // en Create se asigna antes de insertar
                tipoDocumento = new TipoDocumento { codigo = tipo.codigo, descripcion = tipo.descripcion },
                numeroDocumento = numero,
                nombres = (form.nombres ?? "").Trim(),
                apellidos = (form.apellidos ?? "").Trim(),
                fechaNacimiento = form.fechaNacimiento == null
                    ? null
                    : DateTime.SpecifyKind(form.fechaNacimiento.Value.Date, DateTimeKind.Utc),
                correo = string.IsNullOrWhiteSpace(form.correo) ? null : form.correo.Trim(),
                telefono = string.IsNullOrWhiteSpace(form.telefono) ? null : form.telefono.Trim(),
                fechaRegistro = original?.fechaRegistro ?? DateTime.UtcNow
            };

            return (pasajero, errores);
        }

        // ---------- LÓGICA DE NEGOCIO: HISTORIAL DE VIAJES ----------

        // Une las asignaciones del pasajero con los datos del vuelo (referencia vueloId)
        public void CalcularViajes(IEnumerable<Asignacion> asignaciones, IEnumerable<Vuelo> vuelos)
        {
            var vuelosPorId = vuelos.ToDictionary(v => v._id);

            Viajes = asignaciones
                .Where(a => vuelosPorId.ContainsKey(a.vueloId))
                .Select(a => new ViajePasajero
                {
                    VueloId = a.vueloId,
                    Fecha = vuelosPorId[a.vueloId].fechaOperacion,
                    FechaTexto = vuelosPorId[a.vueloId].FechaTexto,
                    Ruta = vuelosPorId[a.vueloId].RutaTexto,
                    Asiento = a.numeroAsiento,
                    ImporteTexto = "$ " + a.importeTramo.ToString("N2", CultureInfo.InvariantCulture),
                    Estado = a.estado
                })
                .OrderBy(v => v.Fecha)
                .ToList();
        }

        // Carga de MongoDB las asignaciones del pasajero y los vuelos correspondientes
        public async Task CargarViajesAsync(AerolineaMongoContext db)
        {
            var asignaciones = await db.Asignaciones.Find(a => a.pasajeroId == _id).ToListAsync();
            if (asignaciones.Count == 0)
            {
                Viajes = new List<ViajePasajero>();
                return;
            }

            var vuelos = await db.Vuelos
                .Find(Builders<Vuelo>.Filter.In(v => v._id, asignaciones.Select(a => a.vueloId).Distinct()))
                .ToListAsync();

            CalcularViajes(asignaciones, vuelos);
        }

        // Mongo no tiene claves foráneas: antes de eliminar se revisan las asignaciones del pasajero
        public static async Task<bool> TieneViajesAsync(AerolineaMongoContext db, string pasajeroId) =>
            await db.Asignaciones.Find(a => a.pasajeroId == pasajeroId).AnyAsync();
    }

    public class PasajeroMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Tipo de documento")]
        [ValidateNever]
        public TipoDocumento tipoDocumento { get; set; } = default!;

        [Display(Name = "Tipo de documento")]
        [Required(ErrorMessage = "Seleccione el tipo de documento.")]
        public string? tipoDocumentoCodigo { get; set; }

        [Display(Name = "Número de documento")]
        [Required(ErrorMessage = "El número de documento es obligatorio.")]
        [RegularExpression(@"^[A-Za-z0-9]{5,20}$", ErrorMessage = "El documento debe tener de 5 a 20 caracteres alfanuméricos.")]
        public string numeroDocumento { get; set; } = default!;

        [Display(Name = "Nombres")]
        [Required(ErrorMessage = "Los nombres son obligatorios.")]
        [StringLength(80, MinimumLength = 2, ErrorMessage = "Los nombres deben tener entre {2} y {1} caracteres.")]
        [RegularExpression(@"^[\p{L}\s'\-\.]+$", ErrorMessage = "Los nombres solo pueden contener letras.")]
        public string nombres { get; set; } = default!;

        [Display(Name = "Apellidos")]
        [Required(ErrorMessage = "Los apellidos son obligatorios.")]
        [StringLength(80, MinimumLength = 2, ErrorMessage = "Los apellidos deben tener entre {2} y {1} caracteres.")]
        [RegularExpression(@"^[\p{L}\s'\-\.]+$", ErrorMessage = "Los apellidos solo pueden contener letras.")]
        public string apellidos { get; set; } = default!;

        [Display(Name = "Fecha de nacimiento")]
        [DataType(DataType.Date)]
        public DateTime? fechaNacimiento { get; set; }

        [Display(Name = "Correo")]
        [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
        [StringLength(120)]
        public string? correo { get; set; }

        [Display(Name = "Teléfono")]
        [RegularExpression(@"^[0-9+\s\-]{7,15}$", ErrorMessage = "El teléfono debe tener de 7 a 15 dígitos.")]
        public string? telefono { get; set; }

        [Display(Name = "Fecha de registro")]
        [ValidateNever]
        [DataType(DataType.DateTime)]
        public DateTime fechaRegistro { get; set; }
    }
}
