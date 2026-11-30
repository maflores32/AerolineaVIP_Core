using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Driver;

namespace AerolineaVIP_Core.Controllers
{
    // CRUD de Pasajeros (parte de la pantalla 20: usuarios, pasajeros y reservas).
    // La validación de la cédula ecuatoriana y las demás reglas están en Pasajero_Partial.cs.
    [Authorize]
    public class PasajeroController : ControladorMongo
    {
        private const string Mod = ModulosPermiso.Pasajeros;

        private readonly AerolineaMongoContext _context;
        private readonly ILogger<PasajeroController> _logger;

        public PasajeroController(AerolineaMongoContext context, ILogger<PasajeroController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // ======================= LISTAR Y DETALLE =======================

        // GET: Pasajero?buscar=texto
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Index(string? buscar)
        {
            var filtro = Builders<Pasajero>.Filter.Empty;

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                var texto = buscar.Trim();
                filtro = Builders<Pasajero>.Filter.Or(
                    Builders<Pasajero>.Filter.Regex(p => p.numeroDocumento, new MongoDB.Bson.BsonRegularExpression(texto, "i")),
                    Builders<Pasajero>.Filter.Regex(p => p.nombres, new MongoDB.Bson.BsonRegularExpression(texto, "i")),
                    Builders<Pasajero>.Filter.Regex(p => p.apellidos, new MongoDB.Bson.BsonRegularExpression(texto, "i")));
            }

            var pasajeros = await _context.Pasajeros
                .Find(filtro)
                .SortBy(p => p.apellidos).ThenBy(p => p.nombres)
                .ToListAsync();

            ViewData["Buscar"] = buscar;
            return View(pasajeros);
        }

        // GET: Pasajero/Details/5
        [AutorizarPermiso(Mod, AccionesPermiso.Ver)]
        public async Task<IActionResult> Details(string id)
        {
            if (!IdValido(id)) return NotFound();

            var pasajero = await BuscarPasajeroAsync(id);
            if (pasajero == null) return NotFound();

            // Historial de viajes (la unión con los vuelos la hace la clase parcial)
            await pasajero.CargarViajesAsync(_context);
            return View(pasajero);
        }

        // ======================= CREAR =======================

        // GET: Pasajero/Create
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create()
        {
            var form = new Pasajero { tipoDocumentoCodigo = Pasajero.DocumentoCedula };
            await CargarListasAsync(form);
            return View(form);
        }

        // POST: Pasajero/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Crear)]
        public async Task<IActionResult> Create(
            [Bind("tipoDocumentoCodigo,numeroDocumento,nombres,apellidos,fechaNacimiento,correo,telefono")] Pasajero form)
        {
            if (ModelState.IsValid)
            {
                var (pasajero, errores) = await Pasajero.ArmarAsync(_context, form, null);
                AgregarErrores(errores);

                if (pasajero != null)
                {
                    try
                    {
                        pasajero.idSql = await _context.SiguienteIdSqlAsync(_context.Pasajeros, p => p.idSql);
                        await _context.Pasajeros.InsertOneAsync(pasajero);
                        TempData["Mensaje"] = "Pasajero registrado correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la creación del pasajero.");
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "el pasajero"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= EDITAR =======================

        // GET: Pasajero/Edit/5
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id)
        {
            if (!IdValido(id)) return NotFound();

            var pasajero = await BuscarPasajeroAsync(id);
            if (pasajero == null) return NotFound();

            pasajero.LlenarFormulario();
            await CargarListasAsync(pasajero);
            return View(pasajero);
        }

        // POST: Pasajero/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Actualizar)]
        public async Task<IActionResult> Edit(string id,
            [Bind("_id,tipoDocumentoCodigo,numeroDocumento,nombres,apellidos,fechaNacimiento,correo,telefono")] Pasajero form)
        {
            if (!IdValido(id) || id != form._id) return NotFound();

            var original = await BuscarPasajeroAsync(id);
            if (original == null) return NotFound();

            if (ModelState.IsValid)
            {
                var (pasajero, errores) = await Pasajero.ArmarAsync(_context, form, original);
                AgregarErrores(errores);

                if (pasajero != null)
                {
                    try
                    {
                        var resultado = await _context.Pasajeros.ReplaceOneAsync(p => p._id == id, pasajero);
                        if (resultado.MatchedCount == 0) return NotFound();

                        TempData["Mensaje"] = "Pasajero actualizado correctamente.";
                        return RedirectToAction(nameof(Index));
                    }
                    catch (MongoWriteException ex)
                    {
                        _logger.LogWarning(ex, "MongoDB rechazó la edición del pasajero {Id}.", id);
                        ModelState.AddModelError(string.Empty, MensajeMongo(ex, "el pasajero"));
                    }
                }
            }

            await CargarListasAsync(form);
            return View(form);
        }

        // ======================= ELIMINAR =======================

        // GET: Pasajero/Delete/5
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> Delete(string id)
        {
            if (!IdValido(id)) return NotFound();

            var pasajero = await BuscarPasajeroAsync(id);
            if (pasajero == null) return NotFound();

            return View(pasajero);
        }

        // POST: Pasajero/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso(Mod, AccionesPermiso.Eliminar)]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (!IdValido(id)) return NotFound();

            var pasajero = await BuscarPasajeroAsync(id);
            if (pasajero == null) return NotFound();

            if (await Pasajero.TieneViajesAsync(_context, id))
            {
                ModelState.AddModelError(string.Empty,
                    "No se puede eliminar: el pasajero tiene viajes registrados.");
                return View("Delete", pasajero);
            }

            await _context.Pasajeros.DeleteOneAsync(p => p._id == id);
            TempData["Mensaje"] = "Pasajero eliminado correctamente.";
            return RedirectToAction(nameof(Index));
        }

        // ======================= MÉTODOS DE APOYO =======================

        private async Task<Pasajero?> BuscarPasajeroAsync(string id) =>
            await _context.Pasajeros.Find(p => p._id == id).FirstOrDefaultAsync();

        private async Task CargarListasAsync(Pasajero form)
        {
            var tipos = await _context.Catalogos
                .Find(c => c.tipo == "TipoDocumentoIdentidad")
                .SortBy(c => c.descripcion)
                .ToListAsync();

            ViewData["TiposDocumento"] = new SelectList(tipos, "codigo", "descripcion", form.tipoDocumentoCodigo);
        }
    }
}
