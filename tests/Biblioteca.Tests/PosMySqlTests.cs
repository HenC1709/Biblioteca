using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Exceptions;
using BibliotecaV2.Infrastructure.Repositories;
using MySqlConnector;

namespace BibliotecaV2.Tests;

[Trait("Categoria", "IntegracionMySql")]
public sealed class PosMySqlTests
{
    private readonly string _cadena = ConexionMySqlPrueba.Validar(
        Environment.GetEnvironmentVariable(ConexionMySqlPrueba.Variable) ?? string.Empty);
    private readonly string _operador = $"prueba_{Guid.NewGuid():N}";
    private readonly string _documento = Guid.NewGuid().ToString("N");
    private readonly PosService _pos;

    public PosMySqlTests()
    {
        _pos = new PosService(_cadena);
        _pos.Inicializar();
        EjecutarSql("""
            INSERT INTO usuarios (nombre, password_hash, rol, fecha_registro)
            VALUES (@operador, @hash, @rol, @fecha)
            """, ("@operador", _operador), ("@hash", BCrypt.Net.BCrypt.HashPassword("solo-prueba", workFactor: 4)),
            ("@rol", (int)Rol.Bibliotecario), ("@fecha", DateTime.Now));
    }

    [MySqlFact]
    public void ConservaCatalogoStockComprobantesYReferenciasAlReabrir()
    {
        Libro libro = CrearLibro("Caja", 4);
        libro.Titulo += " revisado";
        libro.PrecioVenta = 27_750.25m;
        libro.Unidades = 99;
        _pos.GuardarLibro(libro);

        var posReabierto = new PosService(_cadena);
        posReabierto.Inicializar();
        Libro guardado = Assert.Single(posReabierto.ObtenerLibros(), item => item.Id == libro.Id);
        Assert.Equal(libro.Titulo, guardado.Titulo);
        Assert.Equal(libro.Isbn, guardado.Isbn);
        Assert.Equal(27_750.25m, guardado.PrecioVenta);
        Assert.Equal(6_200.50m, guardado.PrecioPrestamo);
        Assert.Equal(4, guardado.Unidades);

        string referenciaVenta = $"VENTA-{_operador}";
        ComprobantePos venta = _pos.Vender([new(libro.Id, 2, guardado.PrecioVenta)], MetodoPago.Tarjeta,
            $" {referenciaVenta} ", _operador);
        Assert.Equal(55_500.50m, venta.Total);
        Assert.Equal(2, Stock(libro.Id));

        string referenciaPrestamo = $"PRESTAMO-{_operador}";
        ComprobantePos prestamo = _pos.Prestar(libro.Id, _documento, "Lector de prueba", 30,
            MetodoPago.Transferencia, $" {referenciaPrestamo} ", _operador, guardado.PrecioPrestamo);
        Assert.Equal(6_200.50m, prestamo.Total);
        Assert.Equal(1, Stock(libro.Id));

        Prestamo activo = Assert.Single(posReabierto.ObtenerPrestamos(), item => item.LibroId == libro.Id);
        Assert.Equal(activo.Id, prestamo.PrestamoId);
        Assert.Equal(EstadoPrestamo.Activo, activo.Estado);
        Assert.Equal(TimeSpan.FromDays(30), activo.FechaLimite - activo.FechaPrestamo);
        Assert.Equal(_documento.ToUpperInvariant(), activo.LectorDocumento);
        Assert.Equal(_operador, activo.UsuarioNombre);
        Assert.Equal(6_200.50m, activo.Tarifa);

        ComprobantePos devolucion = _pos.Devolver(activo.Id, _operador);
        Assert.Equal(activo.Id, devolucion.PrestamoId);
        Assert.Equal(0m, devolucion.Total);
        Assert.Null(devolucion.Metodo);
        Assert.Equal(2, Stock(libro.Id));
        Assert.Throws<InvalidOperationException>(() => _pos.Devolver(activo.Id, _operador));
        Assert.Equal(2, Stock(libro.Id));

        Prestamo devuelto = Assert.Single(posReabierto.ObtenerPrestamos(), item => item.Id == activo.Id);
        Assert.Equal(EstadoPrestamo.Devuelto, devuelto.Estado);
        Assert.NotNull(devuelto.FechaDevolucion);

        ComprobantePos ventaGuardada = Assert.Single(posReabierto.ObtenerVentas(), item => item.Operador == _operador);
        Assert.Equal(venta.Id, ventaGuardada.Id);
        Assert.Equal(referenciaVenta, ventaGuardada.Referencia);
        Assert.Equal(MetodoPago.Tarjeta, ventaGuardada.Metodo);

        List<ComprobantePos> historial = posReabierto.ObtenerComprobantes().Where(item => item.Operador == _operador).ToList();
        Assert.Equal(new[] { devolucion.Id, prestamo.Id, venta.Id }, historial.Select(item => item.Id));
        ComprobantePos prestamoGuardado = Assert.Single(historial, item => item.Id == prestamo.Id);
        Assert.Equal(referenciaPrestamo, prestamoGuardado.Referencia);
        Assert.Equal(MetodoPago.Transferencia, prestamoGuardado.Metodo);
        Assert.Equal(activo.FechaLimite, prestamoGuardado.FechaLimite);
        Assert.Equal(activo.Id, prestamoGuardado.PrestamoId);
    }

    [MySqlFact]
    public async Task DosCajasSoloPuedenCobrarLaUltimaUnidadUnaVez()
    {
        Libro libro = CrearLibro("Última unidad", 1);
        var inicio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<ComprobantePos?> primera = IntentarVentaAsync();
        Task<ComprobantePos?> segunda = IntentarVentaAsync();
        inicio.SetResult();

        ComprobantePos?[] resultados = await Task.WhenAll(primera, segunda).WaitAsync(TimeSpan.FromSeconds(15));
        ComprobantePos ganadora = Assert.Single(resultados.OfType<ComprobantePos>());
        Assert.Equal(libro.PrecioVenta, ganadora.Total);
        Assert.Equal(0, Stock(libro.Id));
        ComprobantePos cobro = Assert.Single(_pos.ObtenerVentas(), item => item.Operador == _operador);
        Assert.Equal(ganadora.Id, cobro.Id);

        Task<ComprobantePos?> IntentarVentaAsync() => Task.Run<ComprobantePos?>(async () =>
        {
            await inicio.Task;
            try
            {
                var caja = new PosService(_cadena);
                return caja.Vender([new(libro.Id, 1, libro.PrecioVenta)], MetodoPago.Efectivo, null, _operador);
            }
            catch (StockInsuficienteException)
            {
                return null;
            }
        });
    }

    [MySqlFact]
    public void MantieneElLimiteDeTresPrestamosYRegistraLaMultaAlDevolver()
    {
        Libro libro = CrearLibro("Multas", 4);
        for (int i = 0; i < 3; i++)
            _pos.Prestar(libro.Id, _documento, "Lector de prueba", 1, MetodoPago.Efectivo, null, _operador);

        Assert.Equal(1, Stock(libro.Id));
        Assert.Throws<LimitePrestamosException>(() =>
            _pos.Prestar(libro.Id, _documento, "Lector de prueba", 1, MetodoPago.Efectivo, null, _operador));
        Assert.Equal(1, Stock(libro.Id));

        Prestamo vencido = _pos.ObtenerPrestamos().First(item => item.LibroId == libro.Id);
        EjecutarSql("""
            UPDATE prestamos SET fecha_limite = @limite, estado = @estado WHERE id = @id
            """, ("@limite", DateTime.Now.AddHours(-60)), ("@estado", (int)EstadoPrestamo.Vencido), ("@id", vencido.Id.ToString()));

        ComprobantePos devolucion = _pos.Devolver(vencido.Id, _operador);
        Assert.Equal(2_000m, devolucion.Total);
        Assert.Null(devolucion.Metodo);
        Assert.Equal(2, Stock(libro.Id));
        Prestamo cerrado = Assert.Single(_pos.ObtenerPrestamos(), item => item.Id == vencido.Id);
        Assert.Equal(EstadoPrestamo.ConMulta, cerrado.Estado);
        Assert.Equal(2_000m, cerrado.Multa);

        ComprobantePos comprobante = Assert.Single(_pos.ObtenerComprobantes(), item => item.Id == devolucion.Id);
        Assert.Equal(2_000m, comprobante.Total);
        Assert.Null(comprobante.Metodo);
        _pos.Prestar(libro.Id, _documento, "Lector de prueba", 1, MetodoPago.Efectivo, null, _operador);
        Assert.Equal(1, Stock(libro.Id));
    }

    [MySqlFact]
    public void RevierteCambiosDeVentaSiFallaOtraLineaOPrecioCambio()
    {
        Libro disponible = CrearLibro("Disponible", 2);
        Libro agotado = CrearLibro("Agotado", 0);

        Assert.Throws<StockInsuficienteException>(() => _pos.Vender(
            [new(agotado.Id, 1, agotado.PrecioVenta), new(disponible.Id, 1, disponible.PrecioVenta)],
            MetodoPago.Efectivo, null, _operador));
        Assert.Throws<InvalidOperationException>(() => _pos.Vender([new(disponible.Id, 1, disponible.PrecioVenta - 1)],
            MetodoPago.Efectivo, null, _operador));
        Assert.Equal(2, Stock(disponible.Id));
        Assert.Equal(0, Stock(agotado.Id));
        Assert.DoesNotContain(_pos.ObtenerComprobantes(), item => item.Operador == _operador);
    }

    [MySqlFact]
    public void UnaReferenciaSeUsaUnaVezPorMetodoDePago()
    {
        Libro libro = CrearLibro("Referencia", 3);
        string referencia = $"PAGO-{_operador}";
        LineaVenta[] lineas = [new(libro.Id, 1, libro.PrecioVenta)];

        _pos.Vender(lineas, MetodoPago.Tarjeta, referencia, _operador);
        Assert.Throws<InvalidOperationException>(() => _pos.Vender(lineas, MetodoPago.Tarjeta, referencia, _operador));
        Assert.Equal(2, Stock(libro.Id));

        _pos.Vender(lineas, MetodoPago.Addi, referencia, _operador);
        Assert.Equal(1, Stock(libro.Id));
        Assert.Equal(new[] { MetodoPago.Tarjeta, MetodoPago.Addi }, _pos.ObtenerVentas()
            .Where(item => item.Operador == _operador && item.Referencia == referencia)
            .Select(item => item.Metodo!.Value)
            .Order());
    }

    [MySqlFact]
    public void ConservaLosPrestamosAnterioresAlPos()
    {
        Libro libro = CrearLibro("Registro anterior", 1);
        EjecutarSql("DELETE FROM libros_pos WHERE libro_id = @id", ("@id", libro.Id));
        Guid id = Guid.NewGuid();
        DateTime ahora = DateTime.Now;
        EjecutarSql("""
            INSERT INTO prestamos (id, libro_id, usuario_nombre, fecha_prestamo, fecha_limite, estado)
            VALUES (@id, @libro, @operador, @fecha, @limite, @estado)
            """, ("@id", id.ToString()), ("@libro", libro.Id), ("@operador", _operador), ("@fecha", ahora),
            ("@limite", ahora.AddDays(7)), ("@estado", (int)EstadoPrestamo.Activo));

        _pos.Inicializar();
        Libro catalogo = Assert.Single(_pos.ObtenerLibros(), item => item.Id == libro.Id);
        Assert.Equal(Libro.PrecioVentaInicial, catalogo.PrecioVenta);
        Assert.Equal(Libro.PrecioPrestamoInicial, catalogo.PrecioPrestamo);
        Prestamo anterior = Assert.Single(_pos.ObtenerPrestamos(), item => item.Id == id);
        Assert.Equal(_operador, anterior.LectorNombre);
        Assert.Null(anterior.LectorDocumento);
        Assert.Equal(id, _pos.Devolver(id, _operador).PrestamoId);
        Assert.Equal(2, Stock(libro.Id));
    }

    [MySqlFact]
    public void SoloUnAdministradorPuedeCrearPersonalYCambiarRoles()
    {
        var repositorio = new MySqlUsuarioRepository(_cadena);
        var personal = new PersonalService(repositorio);
        var auth = new AuthService(repositorio, new SessionService());
        string administrador = $"admin_{Guid.NewGuid():N}";
        string nuevaCuenta = $"personal_{Guid.NewGuid():N}";
        const string passwordPrueba = "solo-prueba";
        EjecutarSql("""
            INSERT INTO usuarios (nombre, password_hash, rol, fecha_registro)
            VALUES (@nombre, @hash, @rol, @fecha)
            """, ("@nombre", administrador), ("@hash", BCrypt.Net.BCrypt.HashPassword(passwordPrueba, workFactor: 4)),
            ("@rol", (int)Rol.Admin), ("@fecha", DateTime.Now));

        Assert.Throws<UnauthorizedAccessException>(() =>
            personal.CambiarRol(_operador, administrador, Rol.Bibliotecario));
        Assert.Throws<InvalidOperationException>(() =>
            personal.CambiarRol(administrador, administrador, Rol.Bibliotecario));
        personal.CrearPersonal(administrador, nuevaCuenta, passwordPrueba, Rol.Bibliotecario);
        Assert.Equal(Rol.Bibliotecario, auth.Login(nuevaCuenta, passwordPrueba).Rol);
        Assert.True(personal.CambiarRol(administrador, nuevaCuenta, Rol.Admin));
        Assert.Equal(Rol.Admin, auth.Login(nuevaCuenta, passwordPrueba).Rol);
    }

    private Libro CrearLibro(string titulo, int stock)
    {
        var libro = new Libro(0, $"{titulo} {_operador}", "Autor de prueba", stock)
        {
            Isbn = "9780385472579",
            PrecioVenta = 25_500.25m,
            PrecioPrestamo = 6_200.50m
        };
        _pos.GuardarLibro(libro);
        Assert.True(libro.Id > 0);
        return libro;
    }

    private int Stock(int id) => Assert.Single(_pos.ObtenerLibros(), libro => libro.Id == id).Unidades;

    private void EjecutarSql(string sql, params (string Nombre, object Valor)[] parametros)
    {
        using var conexion = new MySqlConnection(_cadena);
        conexion.Open();
        using var comando = new MySqlCommand(sql, conexion);
        foreach (var parametro in parametros)
            comando.Parameters.AddWithValue(parametro.Nombre, parametro.Valor);
        Assert.Equal(1, comando.ExecuteNonQuery());
    }
}

internal sealed class MySqlFactAttribute : FactAttribute
{
    public MySqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConexionMySqlPrueba.Variable)))
            Skip = $"Define {ConexionMySqlPrueba.Variable} para habilitar la integración local con MySQL.";
    }
}

internal static class ConexionMySqlPrueba
{
    public const string Variable = "BIBLIOTECA_TEST_MYSQL";
    private const string PrefijoEsquema = "biblioteca_test_";

    public static string Validar(string cadena)
    {
        var builder = new MySqlConnectionStringBuilder(cadena);
        string servidor = builder.Server.ToLowerInvariant();
        bool servidorLocal = servidor is "localhost" or "127.0.0.1" or "::1";
        string esquema = builder.Database;
        bool esquemaPrueba = esquema.Length > PrefijoEsquema.Length && esquema.Length <= 64
            && esquema.StartsWith(PrefijoEsquema, StringComparison.OrdinalIgnoreCase)
            && esquema.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
        if (!servidorLocal || !esquemaPrueba)
            throw new InvalidOperationException($"{Variable} requiere un servidor local y un esquema con prefijo {PrefijoEsquema}.");

        builder.ConnectionProtocol = MySqlConnectionProtocol.Sockets;
        builder.ConnectionTimeout = 5;
        return builder.ConnectionString;
    }
}
