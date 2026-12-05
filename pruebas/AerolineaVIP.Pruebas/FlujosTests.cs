using System.ComponentModel.DataAnnotations;
using AerolineaVIP_Core.Data;
using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace AerolineaVIP.Pruebas
{
    // Base común: MongoDB temporal que se borra al terminar cada prueba
    public abstract class BaseMongo : IAsyncLifetime
    {
        private readonly MongoClient _cliente = new("mongodb://localhost:27017");
        private readonly string _nombre = "VIP_Pruebas_" + Guid.NewGuid().ToString("N");
        protected AerolineaMongoContext Db = default!;
        protected Aeronave Avion = default!;

        protected static string Id() => ObjectId.GenerateNewId().ToString();

        private static Catalogo Cat(string tipo, string codigo) =>
            new() { _id = Id(), tipo = tipo, codigo = codigo, descripcion = codigo };

        public async Task InitializeAsync()
        {
            Db = new AerolineaMongoContext(_cliente.GetDatabase(_nombre));

            var metodo = Cat("MetodoPago", "CREDITO"); metodo.activo = true;
            var marca = Cat("MarcaTarjeta", "VISA"); marca.activa = true; marca.longitudNumero = 16; marca.longitudCodigoSeguridad = 3;
            var pendiente = Cat("EstadoAsignacion", "PENDIENTE"); pendiente.ocupaInventario = true;
            var confirmada = Cat("EstadoAsignacion", "CONFIRMADA"); confirmada.ocupaInventario = true;
            await Db.Catalogos.InsertManyAsync(new[]
            {
                Cat("TipoDocumentoIdentidad", "CEDULA"), Cat("EstadoVuelo", "PROGRAMADO"),
                Cat("EstadoItinerario", "ACTIVO"), metodo, marca, pendiente, confirmada
            });

            Avion = new Aeronave
            {
                _id = Id(),
                idSql = 1,
                matricula = "AV-T1",
                estado = "DISPONIBLE",
                modelo = new ModeloAeronave { idSql = 1, fabricante = "Embraer", nombre = "Phenom", capacidadAsientos = 7 },
                asientos = Aeronave.GenerarAsientos(7)
            };
            await Db.Aeronaves.InsertOneAsync(Avion);
            await Asignacion.CrearIndiceAsientoUnicoAsync(Db);
        }

        public async Task DisposeAsync() => await _cliente.DropDatabaseAsync(_nombre);

        protected static AeropuertoResumen Aeropuerto(string iata) =>
            new() { aeropuertoId = Id(), codigoIATA = iata, nombre = iata, localidad = iata };

        protected async Task<Vuelo> CrearVueloAsync(DateTime salida)
        {
            var vuelo = new Vuelo
            {
                _id = Id(),
                idSql = 1,
                estado = "PROGRAMADO",
                fechaOperacion = DateTime.SpecifyKind(salida.Date, DateTimeKind.Utc),
                frecuencia = new FrecuenciaVuelo { idSql = 1, diaSemana = 1, horaSalida = salida.ToString("HH:mm"), horaLlegada = "23:59" },
                ruta = new RutaVuelo { rutaId = Id(), tarifaReferencial = 115m, origen = Aeropuerto("UIO"), destino = Aeropuerto("GYE") },
                aeronave = new AeronaveVuelo { aeronaveId = Avion._id, matricula = "AV-T1", modelo = "Phenom", fabricante = "Embraer", capacidadAsientos = 7 }
            };
            await Db.Vuelos.InsertOneAsync(vuelo);
            return vuelo;
        }

        protected Task<Vuelo> VueloFuturoAsync() => CrearVueloAsync(Vuelo.AhoraEcuador().AddDays(5));

        protected static Pasajero NuevoPasajero(string documento) =>
            new() { tipoDocumentoCodigo = "CEDULA", numeroDocumento = documento, nombres = "Ana", apellidos = "Prueba" };

        protected async Task<Reserva?> ReservarAsync(string vueloId, string documento = "1710034065", int asiento = 1, string usuario = "u1")
        {
            var r = await Reserva.CrearAsync(Db, usuario, vueloId, new List<int> { asiento }, new List<Pasajero> { NuevoPasajero(documento) }, true);
            return r.Reserva;
        }

        protected Task<(Compra? Compra, List<ValidationResult> Errores)> PagarAsync(Reserva reserva, string tarjeta = "4532015099821234") =>
            Compra.ProcesarPagoAsync(Db, reserva._id, "CREDITO", "VISA", "Ana Prueba", tarjeta, "123", "clave-1");
    }

    // Casos de prueba del enunciado (sección 13.7)
    public class CasosDePruebaTests : BaseMongo
    {
        [Fact]
        public void CP004_AccesoAdministrativoIndebido() =>
            Assert.DoesNotContain("Usuarios.Ver", PermisosPredeterminados.Para(NombresRol.Pasajero));

        [Fact]
        public async Task CP005_BusquedaPorOrigenDestinoFecha()
        {
            var vuelo = await VueloFuturoAsync();
            Assert.Single(await Vuelo.BuscarAsync(Db, "UIO", "GYE", vuelo.fechaOperacion, 1));
        }

        [Fact]
        public async Task CP006_DiaSinOperacion()
        {
            var vuelo = await VueloFuturoAsync();
            Assert.Empty(await Vuelo.BuscarAsync(Db, "UIO", "GYE", vuelo.fechaOperacion.AddDays(1), 1));
        }

        [Fact]
        public async Task CP009_LimiteSieteAsientos()
        {
            var vuelo = await VueloFuturoAsync();
            Assert.Null(await ReservarAsync(vuelo._id, asiento: 8));
        }

        [Fact]
        public async Task CP012_AsientoOcupado()
        {
            var vuelo = await VueloFuturoAsync();
            Assert.NotNull(await ReservarAsync(vuelo._id));
            Assert.Null(await ReservarAsync(vuelo._id, "0000000002", usuario: "u2"));
        }

        [Fact]
        public async Task CP013_SolicitudesConcurrentes()
        {
            var vuelo = await VueloFuturoAsync();
            var resultados = await Task.WhenAll(
                ReservarAsync(vuelo._id),
                ReservarAsync(vuelo._id, "0000000002", usuario: "u2"));
            Assert.Single(resultados, r => r != null);
        }

        [Fact]
        public async Task CP015_CreacionDeReserva()
        {
            var vuelo = await VueloFuturoAsync();
            var reserva = await ReservarAsync(vuelo._id);
            Assert.Equal(Reserva.EstadoPendiente, reserva!.estado);
            Assert.NotNull(reserva.codigoReserva);
        }

        [Fact]
        public async Task CP017_CompraConPagoAprobado()
        {
            var vuelo = await VueloFuturoAsync();
            var pago = await PagarAsync((await ReservarAsync(vuelo._id))!);
            Assert.Equal(Compra.EstadoPagada, pago.Compra!.estado);
        }

        [Fact]
        public async Task CP018_PagoRechazado()
        {
            var vuelo = await VueloFuturoAsync();
            var pago = await PagarAsync((await ReservarAsync(vuelo._id))!, "4532015099820000");
            Assert.NotEqual(Compra.EstadoPagada, pago.Compra!.estado);
        }

        [Fact]
        public async Task CP019_Cancelacion()
        {
            var vuelo = await VueloFuturoAsync();
            var reserva = (await ReservarAsync(vuelo._id))!;
            Assert.Empty(await Reserva.CancelarAsync(Db, reserva));
        }

        [Theory]
        [InlineData(2, true)]     // CP-020: check-in válido
        [InlineData(120, false)]  // CP-021: no autorizado (fuera de la ventana)
        public async Task CP020_CP021_CheckIn(int horas, bool permitido)
        {
            var vuelo = await CrearVueloAsync(Vuelo.AhoraEcuador().AddHours(horas));
            var reserva = (await ReservarAsync(vuelo._id))!;
            await PagarAsync(reserva);
            var asignacion = (await Asignacion.DeReservaAsync(Db, reserva._id))[0];
            var errores = await Asignacion.RegistrarCheckInAsync(Db, asignacion._id, vuelo);
            Assert.Equal(permitido, errores.Count == 0);
        }

        [Fact]
        public async Task CP026_IntegridadReferencial() =>
            Assert.Null(await ReservarAsync(Id()));

        [Fact]
        public void CP027_ValidacionEnServidor() =>
            Assert.NotEmpty(Vuelo.ValidarBusqueda("UIO", "UIO", DateTime.Today.AddDays(-1), 8));

        [Fact]
        public async Task CP028_SolicitudRepetida()
        {
            var vuelo = await VueloFuturoAsync();
            var reserva = (await ReservarAsync(vuelo._id))!;
            await PagarAsync(reserva);
            await PagarAsync(reserva);
            Assert.Equal(1, await Db.Compras.CountDocumentsAsync(c => c.reservaId == reserva._id));
        }
    }
}