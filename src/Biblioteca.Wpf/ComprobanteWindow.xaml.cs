using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using Microsoft.Win32;

namespace BibliotecaV2.Wpf;

public partial class ComprobanteWindow : Window
{
    private const double DpiExportacion = 203.2;
    private const int AltoMaximoPng = 20_000;
    private static readonly CultureInfo CulturaCop = CultureInfo.GetCultureInfo("es-CO");

    private readonly ComprobantePos _comprobante;
    private readonly List<Campo> _datosOperacion;
    private readonly List<Campo> _datosPago;

    private ComprobanteWindow(ComprobantePos comprobante)
    {
        _comprobante = comprobante;
        InitializeComponent();

        Title = $"Comprobante de {comprobante.Concepto.ToLower(CulturaCop)}";
        Encabezado.Text = Title;
        Concepto.Text = comprobante.Concepto.ToUpper(CulturaCop);
        Folio.Text = comprobante.Id.ToString();

        bool devolucion = string.Equals(comprobante.Concepto, "Devolución", StringComparison.OrdinalIgnoreCase);
        bool multaPendiente = devolucion && comprobante.Total > 0;
        EtiquetaImporte.Text = multaPendiente ? "MULTA PENDIENTE" : devolucion ? "MULTA" : "TOTAL";
        Importe.Text = $"{comprobante.Total.ToString("N2", CulturaCop)} COP";
        Detalle.Text = FormatearDetalle(comprobante.Detalle, multaPendiente);

        _datosOperacion =
        [
            new("Fecha", FormatearFecha(comprobante.Fecha)),
            new("Cajero", comprobante.Operador)
        ];
        if (comprobante.PrestamoId is Guid prestamo)
            _datosOperacion.Add(new("Préstamo", prestamo.ToString()));
        if (comprobante.FechaLimite is DateTime limite)
            _datosOperacion.Add(new("Vencimiento", FormatearFecha(limite)));

        _datosPago = [new("Pago", NombrePago(comprobante.Metodo, multaPendiente))];
        if (!string.IsNullOrWhiteSpace(comprobante.Referencia))
            _datosPago.Add(new("Referencia", comprobante.Referencia));

        DatosOperacion.ItemsSource = _datosOperacion;
        DatosPago.ItemsSource = _datosPago;
    }

    internal static void Mostrar(Window owner, ComprobantePos comprobante)
    {
        new ComprobanteWindow(comprobante) { Owner = owner }.ShowDialog();
    }

    private void VistaCargada(object sender, RoutedEventArgs e) => MovimientoVista.Entrar((FrameworkElement)sender);

    private async void GuardarTxt_Click(object sender, RoutedEventArgs e) => await GuardarAsync(comoPng: false);

    private async void GuardarPng_Click(object sender, RoutedEventArgs e) => await GuardarAsync(comoPng: true);

    private async Task GuardarAsync(bool comoPng)
    {
        string extension = comoPng ? ".png" : ".txt";
        var guardar = new SaveFileDialog
        {
            Title = "Guardar comprobante",
            Filter = comoPng ? "Imagen PNG (*.png)|*.png" : "Documento de texto (*.txt)|*.txt",
            DefaultExt = extension,
            FileName = $"Biblioteca-{_comprobante.Id:N}{extension}"
        };
        if (guardar.ShowDialog(this) != true)
            return;

        string ruta = guardar.FileName;
        GuardarTxt.IsEnabled = false;
        GuardarPng.IsEnabled = false;
        try
        {
            if (comoPng)
            {
                BitmapSource? captura = CapturarPapel();
                if (captura is null)
                {
                    MostrarEstado("El comprobante supera el tamaño de una imagen. Puedes guardarlo como TXT.");
                    return;
                }

                await Task.Run(() => GuardarImagen(ruta, captura));
            }
            else
            {
                await File.WriteAllTextAsync(ruta, ConstruirTxt());
            }

            MostrarEstado("Comprobante guardado.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarEstado("No se pudo guardar el archivo. La operación sigue registrada.");
        }
        finally
        {
            GuardarTxt.IsEnabled = true;
            GuardarPng.IsEnabled = true;
        }
    }

    private BitmapSource? CapturarPapel()
    {
        Papel.UpdateLayout();
        var area = new Rect(Papel.RenderSize);
        int ancho = (int)Math.Round(area.Width * DpiExportacion / 96);
        int alto = (int)Math.Ceiling(area.Height * DpiExportacion / 96);
        if (ancho <= 0 || alto <= 0 || alto > AltoMaximoPng)
            return null;

        var dibujo = new DrawingVisual();
        using (DrawingContext contexto = dibujo.RenderOpen())
        {
            var papel = new VisualBrush(Papel)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = area,
                Stretch = Stretch.Fill
            };
            contexto.DrawRectangle(papel, null, area);
        }

        var imagen = new RenderTargetBitmap(ancho, alto, DpiExportacion, DpiExportacion, PixelFormats.Pbgra32);
        imagen.Render(dibujo);
        imagen.Freeze();
        return imagen;
    }

    private static void GuardarImagen(string ruta, BitmapSource captura)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(captura));
        using FileStream archivo = File.Create(ruta);
        encoder.Save(archivo);
    }

    private string ConstruirTxt()
    {
        var texto = new StringBuilder()
            .AppendLine("Biblioteca · Comprobante interno")
            .AppendLine(_comprobante.Concepto)
            .AppendLine($"Operación {_comprobante.Id}");
        foreach (Campo dato in _datosOperacion)
            texto.AppendLine($"{dato.Etiqueta} {dato.Valor}");

        texto.AppendLine().AppendLine(Detalle.Text).AppendLine();
        texto.AppendLine($"{EtiquetaImporte.Text} {Importe.Text}");
        foreach (Campo dato in _datosPago)
            texto.AppendLine($"{dato.Etiqueta} {dato.Valor}");

        return texto.ToString();
    }

    private string FormatearDetalle(string detalle, bool multaPendiente)
    {
        string sufijoMulta = $" · Multa pendiente: {Importe.Text}";
        return multaPendiente && detalle.EndsWith(sufijoMulta, StringComparison.Ordinal)
            ? detalle[..^sufijoMulta.Length]
            : detalle;
    }

    private void MostrarEstado(string estado)
    {
        EstadoExportacion.Text = estado;
        EstadoExportacion.Visibility = Visibility.Visible;
    }

    private static string FormatearFecha(DateTime fecha) => fecha.ToString("dd/MM/yyyy HH:mm", CulturaCop);

    private static string NombrePago(MetodoPago? metodo, bool multaPendiente) => metodo switch
    {
        MetodoPago.Sistecredito => "Sistecrédito",
        null => multaPendiente ? "Pendiente de cobro" : "Sin cobro",
        _ => metodo.ToString() ?? string.Empty
    };

    private sealed record Campo(string Etiqueta, string Valor);
}
