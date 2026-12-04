using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;

namespace BibliotecaV2.Wpf;

public partial class CatalogView : UserControl
{
    private static readonly CultureInfo CulturaCop = CultureInfo.GetCultureInfo("es-CO");
    private static readonly HttpClient ClientePortadas = new()
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 4_000_000
    };

    private readonly Dictionary<string, BitmapImage?> _portadas = new(StringComparer.Ordinal);
    private PosService? _pos;
    private Func<Task>? _actualizar;
    private ListCollectionView? _vista;
    private Libro? _libroEditado;
    private string _filtro = string.Empty;
    private string? _isbnPortada;
    private CancellationTokenSource? _solicitudPortada;

    public CatalogView()
    {
        InitializeComponent();
    }

    public void Configurar(PosService pos, Func<Task> actualizar)
    {
        _pos = pos;
        _actualizar = actualizar;
    }

    public void ActualizarLibros(IReadOnlyList<Libro> libros)
    {
        int? idSeleccionado = (Libros.SelectedItem as Libro)?.Id;
        _vista = new ListCollectionView(libros.ToList());
        _vista.SortDescriptions.Add(new SortDescription(nameof(Libro.Titulo), ListSortDirection.Ascending));
        _vista.Filter = CoincideConBusqueda;
        Libros.ItemsSource = _vista;
        Libros.SelectedItem = libros.FirstOrDefault(libro => libro.Id == idSeleccionado);
        ActualizarConteo();
    }

    private bool CoincideConBusqueda(object elemento)
    {
        if (_filtro.Length == 0)
            return true;

        var libro = (Libro)elemento;
        const CompareOptions opciones = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return CulturaCop.CompareInfo.IndexOf(libro.Titulo, _filtro, opciones) >= 0
            || CulturaCop.CompareInfo.IndexOf(libro.Autor, _filtro, opciones) >= 0
            || libro.Isbn?.Contains(_filtro, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void Busqueda_TextChanged(object sender, TextChangedEventArgs e)
    {
        _filtro = ((TextBox)sender).Text.Trim();
        _vista?.Refresh();
        ActualizarConteo();
    }

    private void ActualizarConteo()
    {
        if (_vista is null)
            return;

        int cantidad = _vista.Count;
        Conteo.Text = cantidad == 1 ? "1 libro" : $"{cantidad} libros";
        SinResultados.Visibility = cantidad == 0 ? Visibility.Visible : Visibility.Collapsed;
        SinResultados.Text = _filtro.Length == 0
            ? "El catálogo aún no tiene libros."
            : "No hay libros que coincidan con tu búsqueda.";
    }

    private void Libros_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _solicitudPortada?.Cancel();
        _solicitudPortada = null;

        Libro? libro = Libros.SelectedItem as Libro;
        string? isbn = libro?.Isbn;
        TituloSeleccionado.Text = libro?.Titulo ?? "Selecciona un libro";
        AutorSeleccionado.Text = libro?.Autor ?? string.Empty;
        IsbnSeleccionado.Text = string.IsNullOrWhiteSpace(isbn) ? string.Empty : $"ISBN {isbn}";
        MarcoPortada.Visibility = libro is null ? Visibility.Collapsed : Visibility.Visible;
        EditarLibro.Visibility = libro is null ? Visibility.Collapsed : Visibility.Visible;

        _isbnPortada = NormalizarIsbn(isbn);
        CargarPortada.Visibility = _isbnPortada is null ? Visibility.Collapsed : Visibility.Visible;
        CargarPortada.IsEnabled = true;
        Portada.Source = null;
        FuentePortada.Visibility = Visibility.Collapsed;
        EstadoPortada.Text = _isbnPortada is null ? "ISBN no disponible para consultar la portada." : "Portada por ISBN";
    }

    private async void CargarPortada_Click(object sender, RoutedEventArgs e)
    {
        if (_isbnPortada is not { } isbn || _solicitudPortada is not null)
            return;

        if (_portadas.TryGetValue(isbn, out BitmapImage? portada))
        {
            MostrarPortada(portada);
            return;
        }

        using var solicitud = new CancellationTokenSource();
        _solicitudPortada = solicitud;
        EstadoPortada.Text = "Consultando Open Library…";
        CargarPortada.IsEnabled = false;

        try
        {
            string url = $"https://covers.openlibrary.org/b/isbn/{Uri.EscapeDataString(isbn)}-M.jpg?default=false";
            using HttpResponseMessage respuesta = await ClientePortadas.GetAsync(url, solicitud.Token);
            if (respuesta.StatusCode != HttpStatusCode.NotFound)
            {
                respuesta.EnsureSuccessStatusCode();
                using Stream imagen = await respuesta.Content.ReadAsStreamAsync(solicitud.Token);
                portada = DecodificarPortada(imagen);
            }

            if (_solicitudPortada == solicitud)
            {
                _portadas[isbn] = portada;
                MostrarPortada(portada);
            }
        }
        catch (Exception) when (solicitud.IsCancellationRequested)
        {
            // Cambió la selección mientras se descargaba la portada.
        }
        catch (Exception)
        {
            if (_solicitudPortada == solicitud)
                EstadoPortada.Text = "La portada no está disponible en este momento.";
        }
        finally
        {
            if (_solicitudPortada == solicitud)
            {
                _solicitudPortada = null;
                CargarPortada.IsEnabled = true;
            }
        }
    }

    private static BitmapImage DecodificarPortada(Stream imagen)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelHeight = 340;
        bitmap.StreamSource = imagen;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void MostrarPortada(BitmapImage? portada)
    {
        Portada.Source = portada;
        EstadoPortada.Text = portada is null ? "Open Library no tiene una portada para este ISBN." : string.Empty;
        FuentePortada.Visibility = portada is null ? Visibility.Collapsed : Visibility.Visible;
        CargarPortada.Visibility = Visibility.Collapsed;
        if (portada is not null)
            MovimientoVista.Entrar(Portada, 3);
    }

    private static string? NormalizarIsbn(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return null;

        string isbn = string.Concat(valor.Where(c => c != '-' && !char.IsWhiteSpace(c))).ToUpperInvariant();
        return isbn.Length switch
        {
            10 when isbn.Take(9).All(char.IsAsciiDigit) && (char.IsAsciiDigit(isbn[9]) || isbn[9] == 'X') => isbn,
            13 when isbn.All(char.IsAsciiDigit) => isbn,
            _ => null
        };
    }

    private void NuevoLibro_Click(object sender, RoutedEventArgs e) => AbrirEditor(null);

    private void EditarLibro_Click(object sender, RoutedEventArgs e)
    {
        if (Libros.SelectedItem is Libro libro)
            AbrirEditor(libro);
    }

    private void AbrirEditor(Libro? libro)
    {
        _libroEditado = libro;
        TituloEditor.Text = libro is null ? "Nuevo libro" : "Editar libro";
        CampoTitulo.Text = libro?.Titulo ?? string.Empty;
        CampoAutor.Text = libro?.Autor ?? string.Empty;
        CampoIsbn.Text = libro?.Isbn ?? string.Empty;
        CampoStock.Text = "0";
        CampoVenta.Text = (libro?.PrecioVenta ?? Libro.PrecioVentaInicial).ToString("0.##", CulturaCop);
        CampoPrestamo.Text = (libro?.PrecioPrestamo ?? Libro.PrecioPrestamoInicial).ToString("0.##", CulturaCop);
        EditorStock.Visibility = libro is null ? Visibility.Visible : Visibility.Collapsed;
        EstadoCatalogo.Visibility = Visibility.Collapsed;
        EstadoEditor.Visibility = Visibility.Collapsed;
        MostrarEditor(true);
        CampoTitulo.Focus();
    }

    private void CancelarEdicion_Click(object sender, RoutedEventArgs e) => MostrarEditor(false);

    private void MostrarEditor(bool activo)
    {
        Editor.Visibility = activo ? Visibility.Visible : Visibility.Collapsed;
        Ficha.Visibility = activo ? Visibility.Collapsed : Visibility.Visible;
        NuevoLibro.IsEnabled = !activo;
        Busqueda.IsEnabled = !activo;
        Libros.IsEnabled = !activo;
        MovimientoVista.Entrar(activo ? Editor : Ficha);
    }

    private async void GuardarLibro_Click(object sender, RoutedEventArgs e)
    {
        if (_pos is not { } pos || _actualizar is not { } actualizar || PrepararLibro() is not { } libro)
            return;

        EstadoEditor.Visibility = Visibility.Collapsed;
        Editor.IsEnabled = false;

        try
        {
            await Task.Run(() => pos.GuardarLibro(libro));
        }
        catch (ArgumentException ex)
        {
            MostrarErrorEditor(ex.Message);
            return;
        }
        catch (InvalidOperationException ex)
        {
            MostrarErrorEditor(ex.Message);
            return;
        }
        catch (Exception)
        {
            MostrarErrorEditor("No se pudo guardar el libro. Comprueba la conexión e inténtalo nuevamente.");
            return;
        }
        finally
        {
            Editor.IsEnabled = true;
        }

        MostrarEditor(false);
        EstadoCatalogo.Text = "Libro guardado.";
        EstadoCatalogo.Visibility = Visibility.Visible;

        try
        {
            await actualizar();
            if (_vista?.OfType<Libro>().FirstOrDefault(item => item.Id == libro.Id) is { } guardado)
            {
                Libros.SelectedItem = guardado;
                Libros.ScrollIntoView(guardado);
            }
        }
        catch (Exception)
        {
            EstadoCatalogo.Text = "El libro se guardó. No se pudo actualizar la lista del catálogo.";
        }
    }

    private Libro? PrepararLibro()
    {
        if (string.IsNullOrWhiteSpace(CampoTitulo.Text) || string.IsNullOrWhiteSpace(CampoAutor.Text))
        {
            MostrarErrorEditor("Indica el título y el autor.");
            return null;
        }

        string? isbn = NormalizarIsbn(CampoIsbn.Text);
        if (!string.IsNullOrWhiteSpace(CampoIsbn.Text) && isbn is null)
        {
            MostrarErrorEditor("Escribe un ISBN de 10 o 13 caracteres o deja el campo vacío.");
            return null;
        }

        if (!IntentarLeerPrecio(CampoVenta.Text, out decimal venta) || !IntentarLeerPrecio(CampoPrestamo.Text, out decimal prestamo))
        {
            MostrarErrorEditor("Escribe precios en COP sin separadores de miles. Usa coma para hasta dos decimales.");
            return null;
        }

        int unidades = _libroEditado?.Unidades ?? 0;
        if (_libroEditado is null && !int.TryParse(CampoStock.Text.Trim(), NumberStyles.None, CulturaCop, out unidades))
        {
            MostrarErrorEditor("El stock inicial debe ser un número entero igual o mayor que cero.");
            return null;
        }

        return new Libro(_libroEditado?.Id ?? 0, CampoTitulo.Text.Trim(), CampoAutor.Text.Trim(), unidades)
        {
            Isbn = isbn,
            PrecioVenta = venta,
            PrecioPrestamo = prestamo,
            FechaIngreso = _libroEditado?.FechaIngreso ?? DateTime.Now
        };
    }

    private static bool IntentarLeerPrecio(string valor, out decimal precio)
    {
        return decimal.TryParse(valor.Trim(), NumberStyles.AllowDecimalPoint, CulturaCop, out precio)
            && decimal.Round(precio, 2) == precio;
    }

    private void MostrarErrorEditor(string mensaje)
    {
        EstadoEditor.Text = mensaje;
        EstadoEditor.Visibility = Visibility.Visible;
    }
}
