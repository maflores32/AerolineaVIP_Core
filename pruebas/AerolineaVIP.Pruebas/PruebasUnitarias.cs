using AerolineaVIP_Core.Models;
using AerolineaVIP_Core.Roles;
using MongoDB.Driver;
using Xunit;

namespace AerolineaVIP.Pruebas
{
    // Pruebas unitarias conceptuales PU-01 a PU-08
    public class PruebasUnitariasTests : BaseMongo
    {
        [Fact]
        public async Task PU01_CapacidadDeAeronave()
        {
            var vuelo = await VueloFuturoAsync();
            var asientos = Enumerable.Range(1, 8).ToList();
            var pasajeros = asientos.Select(n => NuevoPasajero("000000000" + n)).ToList();
            var r = await Reserva.CrearAsync(Db, "u1", vuelo._id, asientos, pasajeros, true);
            Assert.Null(r.Reserva);
        }

        [Fact]
        public async Task PU02_ValidacionDeDiaDeOperacion()
        {
            await Db.Rutas.InsertOneAsync(new Ruta
            {
                _id = Id(),
                idSql = 1,
                activa = true,
                tarifaReferencial = 115m,
                origen = Aeropuerto("UIO"),
                destino = Aeropuerto("GYE"),
                frecuencias = new() { new FrecuenciaRuta { idSql = 1, diaSemana = 2, horaSalida = "08:00", horaLlegada = "09:00", activa = true } }
            });
            var hoy = Vuelo.HoyUtc();
            var lunes = hoy.AddDays(((int)DayOfWeek.Monday - (int)hoy.DayOfWeek + 7) % 7 + 7);

            var r = await Vuelo.ArmarAsync(Db, new Vuelo { frecuenciaIdSql = 1, fechaOperacion = lunes, estado = "PROGRAMADO" }, null);
            Assert.Null(r.Vuelo);
        }

        [Fact]
        public async Task PU03_ContinuidadDeTramos()
        {
            var primero = await VueloFuturoAsync();   // UIO a GYE
            var segundo = await VueloFuturoAsync();   // UIO a GYE: no enlaza
            var form = new Itinerario
            {
                referencia = "IT-T1",
                nombre = "Prueba",
                estado = "ACTIVO",
                vuelosSeleccionados = new() { primero._id, segundo._id }
            };
            var r = await Itinerario.ArmarAsync(Db, form, null);
            Assert.Contains(r.Errores, e => e.ErrorMessage!.Contains("no enlaza"));
        }

        [Fact]
        public async Task PU04_AsientoNoValido()
        {
            var vuelo = await VueloFuturoAsync();
            Assert.Null(await ReservarAsync(vuelo._id, asiento: 99));
        }

        [Fact]
        public async Task PU05_TransicionDeReservaNoPermitida()
        {
            var vuelo = await VueloFuturoAsync();
            var reserva = (await ReservarAsync(vuelo._id))!;
            await Reserva.CancelarAsync(Db, reserva);
            var actual = await Db.Reservas.Find(r => r._id == reserva._id).FirstAsync();
            Assert.NotEmpty(await Reserva.CancelarAsync(Db, actual));
        }

        [Fact]
        public async Task PU06_PagoRechazadoNoQuedaPagado()
        {
            var vuelo = await VueloFuturoAsync();
            var reserva = (await ReservarAsync(vuelo._id))!;
            await PagarAsync(reserva, "4532015099820000");
            var actual = await Db.Reservas.Find(r => r._id == reserva._id).FirstAsync();
            Assert.Equal(Reserva.EstadoPendiente, actual.estado);
        }

        [Fact]
        public void PU07_AccionFueraDelRol() =>
            Assert.DoesNotContain("Vuelos.Crear", PermisosPredeterminados.Para(NombresRol.Pasajero));

        [Theory]
        [InlineData("1710034065", true)]
        [InlineData("", false)]
        [InlineData("123", false)]
        public void PU08_ValidacionDeDatos(string cedula, bool esperado) =>
            Assert.Equal(esperado, Pasajero.CedulaEsValida(cedula));
    }
}