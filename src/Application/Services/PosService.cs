using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Infrastructure.Repositories;

namespace BibliotecaV2.Application.Services;

public sealed class PosService(string conexion)
{
    public const int LimitePrestamosActivos = 3;
    public const int DiasMaximosPrestamo = 30;
    public const decimal MultaPorDia = 1_000m;
    internal const decimal ImporteMaximo = 9_999_999_999_999.99m;

    private readonly MySqlPosRepository _repositorio = new(conexion);

    public void Inicializar() => _repositorio.Inicializar();

    public List<Libro> ObtenerLibros() => _repositorio.ObtenerLibros();

    public void GuardarLibro(Libro libro)
    {
        ArgumentNullException.ThrowIfNull(libro);
        ArgumentOutOfRangeException.ThrowIfNegative(libro.Id);
        ArgumentOutOfRangeException.ThrowIfNegative(libro.Unidades);
        var titulo = Requerido(libro.Titulo, 255, "título");
        var autor = Requerido(libro.Autor, 255, "autor");
        var isbn = Opcional(libro.Isbn, 32, "ISBN");
        ValidarImporte(libro.PrecioVenta);
        ValidarImporte(libro.PrecioPrestamo);
        _repositorio.GuardarLibro(libro, titulo, autor, isbn);
    }

    public ComprobantePos Vender(IReadOnlyList<LineaVenta> lineas, MetodoPago metodo, string? referencia, string operador)
    {
        if (metodo is not (MetodoPago.Efectivo or MetodoPago.Tarjeta or MetodoPago.Addi or MetodoPago.Sistecredito))
            throw new ArgumentException("Para ventas selecciona efectivo, tarjeta, Addi o Sistecrédito.", nameof(metodo));

        ArgumentNullException.ThrowIfNull(lineas);
        if (lineas.Count == 0)
            throw new ArgumentException("Agrega al menos un libro a la venta.", nameof(lineas));

        var lineasOrdenadas = lineas.OrderBy(linea => linea.LibroId).ToList();
        var vistos = new HashSet<int>();
        foreach (var linea in lineasOrdenadas)
        {
            if (linea.LibroId <= 0 || linea.Cantidad <= 0 || !vistos.Add(linea.LibroId))
                throw new ArgumentException("Cada libro debe aparecer una sola vez con una cantidad positiva.", nameof(lineas));
            ValidarImporte(linea.PrecioUnitario);
        }

        return _repositorio.Vender(lineasOrdenadas, metodo, ValidarPago(metodo, referencia), Requerido(operador, 100, "operador"));
    }

    public ComprobantePos Prestar(int libroId, string lectorDocumento, string lectorNombre, int dias,
        MetodoPago metodo, string? referencia, string operador, decimal? precioEsperado = null)
    {
        if (metodo is not (MetodoPago.Efectivo or MetodoPago.Transferencia))
            throw new ArgumentException("Para préstamos selecciona efectivo o transferencia.", nameof(metodo));

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(libroId);
        if (dias is < 1 or > DiasMaximosPrestamo)
            throw new ArgumentException($"El plazo debe estar entre 1 y {DiasMaximosPrestamo} días.", nameof(dias));
        if (precioEsperado is decimal precio)
            ValidarImporte(precio);

        var documento = Requerido(lectorDocumento, 40, "documento del lector").ToUpperInvariant();
        var nombre = Requerido(lectorNombre, 150, "nombre del lector");
        return _repositorio.Prestar(libroId, documento, nombre, dias, metodo, ValidarPago(metodo, referencia),
            Requerido(operador, 100, "operador"), precioEsperado);
    }

    public List<Prestamo> ObtenerPrestamos() => _repositorio.ObtenerPrestamos();

    public ComprobantePos Devolver(Guid id, string operador)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Selecciona un préstamo para devolver.", nameof(id));
        return _repositorio.Devolver(id, Requerido(operador, 100, "operador"));
    }

    public List<ComprobantePos> ObtenerVentas() => _repositorio.ObtenerVentas();

    public List<ComprobantePos> ObtenerComprobantes() => _repositorio.ObtenerComprobantes();

    public static decimal CalcularMulta(DateTime fechaLimite, DateTime fechaDevolucion)
    {
        var diasCompletos = Math.Max(0, (fechaDevolucion - fechaLimite).Days);
        return diasCompletos * MultaPorDia;
    }

    internal static void ValidarImporte(decimal importe)
    {
        if (importe < 0 || importe > ImporteMaximo || decimal.Round(importe, 2) != importe)
            throw new ArgumentException("El importe debe ser válido y tener hasta dos decimales.");
    }

    private static string? ValidarPago(MetodoPago metodo, string? referencia)
    {
        return metodo == MetodoPago.Efectivo ? null : Requerido(referencia, 100, "referencia de pago");
    }

    private static string Requerido(string? valor, int maximo, string campo)
    {
        return Opcional(valor, maximo, campo) ?? throw new ArgumentException($"Completa el campo {campo}.");
    }

    private static string? Opcional(string? valor, int maximo, string campo)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return null;

        string limpio = valor.Trim();
        if (limpio.Length > maximo || limpio.Any(char.IsControl))
            throw new ArgumentException($"El campo {campo} admite hasta {maximo} caracteres de texto.");
        return limpio;
    }
}
