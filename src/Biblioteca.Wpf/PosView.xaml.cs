using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Exceptions;

namespace BibliotecaV2.Wpf;

public partial class PosView : UserControl
{
    private static readonly CultureInfo CulturaCop = CultureInfo.GetCultureInfo("es-CO");
    private static readonly OpcionPago PagoEfectivo = new(MetodoPago.Efectivo, "Efectivo");
    private static readonly OpcionPago[] PagosVenta =
    [
        PagoEfectivo,
        new(MetodoPago.Tarjeta, "Tarjeta"),
        new(MetodoPago.Addi, "Addi"),
        new(MetodoPago.Sistecredito, "Sistecrédito")
    ];
    private static readonly OpcionPago[] PagosPrestamo =
    [
        PagoEfectivo,
        new(MetodoPago.Transferencia, "Transferencia")
    ];

    private readonly ObservableCollection<ItemCarrito> _carrito = [];
    private IReadOnlyList<Libro> _libros = [];
    private PosService? _pos;
    private string _operador = "";
    private Func<Task>? _actualizar;
    private bool _lista;
    private bool _registrando;

    public PosView()
    {
        InitializeComponent();
        CartList.ItemsSource = _carrito;
        _lista = true;
        AplicarModo();
        ActualizarVencimiento();
    }

    public void Configurar(PosService pos, string operador, Func<Task> actualizar)
    {
        _pos = pos;
        _operador = operador;
        _actualizar = actualizar;
        ActualizarResumen();
    }

    public void ActualizarLibros(IReadOnlyList<Libro> libros)
    {
        _libros = libros;
        ActualizarCatalogo();
    }

    private bool EsPrestamo => LoanMode.IsChecked == true;
    private Libro? LibroSeleccionado => (BooksGrid.SelectedItem as ItemCatalogo)?.Libro;
    private OpcionPago? PagoSeleccionado => PaymentInput.SelectedItem as OpcionPago;

    private decimal Total => EsPrestamo
        ? LibroSeleccionado?.PrecioPrestamo ?? 0
        : _carrito.Sum(item => item.Subtotal);

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_lista)
            return;

        OcultarEstado();
        AplicarModo();
        MostrarTransicion(OperationFields);
    }

    private void AplicarModo()
    {
        double inicio = ModeIndicator.X;
        double destino = EsPrestamo ? SaleMode.ActualWidth : 0;
        ModeIndicator.BeginAnimation(TranslateTransform.XProperty, null);
        ModeIndicator.X = destino;
        if (IsLoaded && UsarAnimacion && inicio != destino)
            ModeIndicator.BeginAnimation(TranslateTransform.XProperty, CrearTransicion(inicio, destino));

        CartPanel.Visibility = EsPrestamo ? Visibility.Collapsed : Visibility.Visible;
        AddToCartPanel.Visibility = CartPanel.Visibility;
        LoanPanel.Visibility = EsPrestamo ? Visibility.Visible : Visibility.Collapsed;
        CartCount.Visibility = CartPanel.Visibility;
        OperationHeading.Text = EsPrestamo ? "Préstamo actual" : "Venta actual";
        PriceColumn.Header = EsPrestamo ? "Tarifa" : "Precio";
        PaymentInput.ItemsSource = EsPrestamo ? PagosPrestamo : PagosVenta;
        PaymentInput.SelectedIndex = 0;
        CashReceivedInput.Clear();
        ReferenceInput.Clear();
        ActualizarCatalogo();
    }

    private void PosView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_registrando && (e.Key == Key.F2 || (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)))
        {
            e.Handled = true;
            EnfocarBusqueda();
        }
    }

    private void FocusSearch_Click(object sender, RoutedEventArgs e) => EnfocarBusqueda();

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchInput.Clear();
        EnfocarBusqueda();
    }

    private void EnfocarBusqueda()
    {
        SearchInput.Focus();
        SearchInput.SelectAll();
    }

    private void SearchInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down && BooksGrid.Items.Count > 0)
        {
            int paso = e.Key == Key.Down ? 1 : -1;
            BooksGrid.SelectedIndex = Math.Clamp(BooksGrid.SelectedIndex + paso, 0, BooksGrid.Items.Count - 1);
            BooksGrid.ScrollIntoView(BooksGrid.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (BooksGrid.SelectedIndex < 0 && !string.IsNullOrWhiteSpace(SearchInput.Text) && BooksGrid.Items.Count > 0)
                BooksGrid.SelectedIndex = 0;
            PrepararLibroSeleccionado();
        }
    }

    private void BooksGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            PrepararLibroSeleccionado();
        }
    }

    private void QuantityInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AgregarSeleccionado();
        }
    }

    private void PrepararLibroSeleccionado()
    {
        if (!EsPrestamo)
            AgregarSeleccionado();
        else if (LibroSeleccionado is { Unidades: > 0 })
        {
            OcultarEstado();
            ReaderNameInput.Focus();
            ReaderNameInput.SelectAll();
        }
    }

    private void SearchInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_lista)
            ActualizarCatalogo();
    }

    private void ActualizarCatalogo()
    {
        string consulta = SearchInput.Text.Trim();
        int? idSeleccionado = LibroSeleccionado?.Id;
        var filas = _libros
            .Where(libro => Coincide(libro.Titulo, consulta)
                || Coincide(libro.Autor, consulta)
                || libro.Isbn?.Contains(consulta, StringComparison.OrdinalIgnoreCase) == true)
            .Select(libro => new ItemCatalogo(libro, FormatoCop(EsPrestamo ? libro.PrecioPrestamo : libro.PrecioVenta)))
            .ToArray();

        BooksGrid.ItemsSource = filas;
        BooksGrid.SelectedItem = filas.FirstOrDefault(fila => fila.Libro.Id == idSeleccionado);
        ResultsCount.Text = filas.Length == 1 ? "1 título" : $"{filas.Length} títulos";
        ClearSearchButton.Visibility = SearchInput.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        BooksEmptyMessage.Text = consulta.Length > 0 ? "Sin coincidencias." : "No hay libros para mostrar.";
        BooksEmptyMessage.Visibility = filas.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ActualizarResumen();
    }

    private void BooksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_lista)
            ActualizarResumen();
    }

    private void AddToCart_Click(object sender, RoutedEventArgs e) => AgregarSeleccionado();

    private void AgregarSeleccionado()
    {
        if (LibroSeleccionado is not Libro libro)
            return;

        if (!int.TryParse(QuantityInput.Text, out int cantidad) || cantidad <= 0)
        {
            MostrarEstado("Ingresa una cantidad mayor que cero.", true);
            QuantityInput.Focus();
            return;
        }

        if (AjustarCantidad(libro.Id, cantidad))
        {
            QuantityInput.Text = "1";
            MostrarEstado(cantidad == 1 ? "Se agregó 1 ejemplar al carrito." : $"Se agregaron {cantidad} ejemplares al carrito.", false);
            EnfocarBusqueda();
        }
    }

    private void DecreaseCart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCarrito item })
            AjustarCantidad(item.Linea.LibroId, -1);
    }

    private void IncreaseCart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemCarrito item })
            AjustarCantidad(item.Linea.LibroId, 1);
    }

    private bool AjustarCantidad(int libroId, int variacion)
    {
        var anterior = _carrito.FirstOrDefault(item => item.Linea.LibroId == libroId);
        long cantidad = (long)(anterior?.Cantidad ?? 0) + variacion;
        if (cantidad <= 0)
        {
            if (anterior is null)
                return false;
            _carrito.Remove(anterior);
            ActualizarCarrito();
            return true;
        }

        Libro? libro = _libros.FirstOrDefault(libro => libro.Id == libroId);
        if (variacion > 0 && (libro is null || cantidad > libro.Unidades))
        {
            MostrarEstado(libro is null ? "El libro ya no se encuentra en el catálogo."
                : $"Hay {libro.Unidades} unidades disponibles de «{libro.Titulo}».", true);
            return false;
        }
        if (variacion > 0 && anterior is not null && anterior.Linea.PrecioUnitario != libro?.PrecioVenta)
        {
            MostrarEstado("El precio cambió. Quita la línea y agrega el libro con el precio actual.", true);
            return false;
        }

        if (anterior is null)
        {
            if (libro is null)
                return false;
            anterior = new ItemCarrito(new LineaVenta(libro.Id, (int)cantidad, libro.PrecioVenta), libro.Titulo);
            _carrito.Add(anterior);
        }
        else
            anterior.CambiarCantidad((int)cantidad);

        CartList.SelectedItem = anterior;
        ActualizarCarrito();
        return true;
    }

    private void ActualizarCarrito()
    {
        OcultarEstado();
        ActualizarResumen();
        MostrarTransicion(TotalAmount);
    }

    private void RemoveCart_Click(object sender, RoutedEventArgs e)
    {
        if (CartList.SelectedItem is ItemCarrito item)
            _carrito.Remove(item);

        ActualizarCarrito();
    }

    private void CartList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_lista)
            ActualizarResumen();
    }

    private void FormInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_lista)
            return;

        if (sender == LoanDaysInput)
            ActualizarVencimiento();
        if (!_registrando)
            OcultarEstado();
        ActualizarResumen();
    }

    private void ActualizarVencimiento()
    {
        LoanDueDate.Text = LeerDias(out int dias)
            ? $"Vence el {DateTime.Today.AddDays(dias):dd/MM/yyyy}"
            : "Revisa el plazo";
    }

    private bool LeerDias(out int dias) =>
        int.TryParse(LoanDaysInput.Text, out dias) && dias is >= 1 and <= PosService.DiasMaximosPrestamo;

    private void PaymentInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_lista)
            return;

        bool esEfectivo = PagoSeleccionado?.Metodo == MetodoPago.Efectivo;
        CashPanel.Visibility = esEfectivo ? Visibility.Visible : Visibility.Collapsed;
        ReferencePanel.Visibility = !esEfectivo && PagoSeleccionado is not null ? Visibility.Visible : Visibility.Collapsed;
        CashReceivedInput.Clear();
        ReferenceInput.Clear();
        ActualizarResumen();
        MostrarTransicion(esEfectivo ? CashPanel : ReferencePanel);
    }

    private void ActualizarResumen()
    {
        Libro? seleccionado = LibroSeleccionado;
        int agregados = _carrito.FirstOrDefault(item => item.Linea.LibroId == seleccionado?.Id)?.Cantidad ?? 0;
        int stock = Math.Max(0, seleccionado?.Unidades ?? 0);
        int restantes = Math.Max(0, stock - agregados);
        AddToCartButton.IsEnabled = int.TryParse(QuantityInput.Text, out int cantidad) && cantidad > 0 && cantidad <= restantes;
        SelectedLoanBook.Text = seleccionado switch
        {
            { Unidades: > 0 } => seleccionado.Titulo,
            not null => $"{seleccionado.Titulo} · sin unidades disponibles",
            null => "Selecciona un libro del catálogo."
        };
        CartEmptyMessage.Visibility = _carrito.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CartList.Visibility = _carrito.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RemoveCartButton.Visibility = CartList.Visibility;
        RemoveCartButton.IsEnabled = CartList.SelectedItem is not null;
        long ejemplares = _carrito.Sum(item => (long)item.Cantidad);
        CartCount.Text = ejemplares == 1 ? "1 ejemplar" : $"{ejemplares} ejemplares";
        foreach (var item in _carrito)
        {
            var libro = _libros.FirstOrDefault(libro => libro.Id == item.Linea.LibroId);
            item.PuedeAumentar = libro is not null && item.Cantidad < libro.Unidades && item.Linea.PrecioUnitario == libro.PrecioVenta;
        }

        SearchHelp.Text = EsPrestamo ? "↑ ↓ recorren los títulos. Enter pasa al lector."
            : seleccionado is null ? "↑ ↓ recorren los títulos. Enter agrega el seleccionado."
            : restantes == 1 ? "Queda 1 ejemplar por agregar. Enter agrega el seleccionado."
            : $"Quedan {restantes} ejemplares por agregar. Enter agrega el seleccionado.";

        string? pendiente = ObtenerPendiente();
        RegisterButton.IsEnabled = _pos is not null && !_registrando && pendiente is null;
        RegisterButton.Content = _registrando ? "Registrando…" : EsPrestamo ? "Registrar préstamo" : "Registrar venta";
        string disponibilidad = _registrando ? "Confirmando la operación." : pendiente ?? "Listo para registrar.";
        if (ReadinessNotice.Text != disponibilidad)
            ReadinessNotice.Text = disponibilidad;
        TotalAmount.Text = FormatoCop(Total);
        ActualizarCambio();
    }

    private string? ObtenerPendiente()
    {
        if (EsPrestamo)
        {
            if (LibroSeleccionado is not { Unidades: > 0 })
                return "Selecciona un libro disponible.";
            if (!CampoCompleto(ReaderNameInput.Text) || !CampoCompleto(ReaderDocumentInput.Text))
                return "Completa el nombre y documento del lector.";
            if (!LeerDias(out _))
                return $"Indica un plazo entre 1 y {PosService.DiasMaximosPrestamo} días.";
        }
        else
        {
            if (_carrito.Count == 0)
                return "Agrega libros al carrito.";
            foreach (var item in _carrito)
            {
                var libro = _libros.FirstOrDefault(libro => libro.Id == item.Linea.LibroId);
                if (libro is null || item.Cantidad > libro.Unidades)
                    return "Ajusta las cantidades del carrito al stock disponible.";
                if (libro.PrecioVenta != item.Linea.PrecioUnitario)
                    return "Quita la línea cuyo precio cambió y vuelve a agregarla.";
            }
        }

        if (PagoSeleccionado is not OpcionPago pago)
            return "Selecciona un medio de pago.";
        if (pago.Metodo != MetodoPago.Efectivo)
            return CampoCompleto(ReferenceInput.Text) ? null : "Ingresa la referencia del pago aprobado.";
        if (Total == 0 && string.IsNullOrWhiteSpace(CashReceivedInput.Text))
            return null;
        return LeerEfectivo(out decimal recibido) && recibido >= Total ? null : "Ingresa el efectivo recibido para cubrir el total.";
    }

    private bool LeerEfectivo(out decimal recibido) =>
        decimal.TryParse(CashReceivedInput.Text, NumberStyles.Number, CulturaCop, out recibido)
        && recibido >= 0 && decimal.Round(recibido, 2) == recibido;

    private void ActualizarCambio()
    {
        ChangeAmount.Text = LeerEfectivo(out decimal recibido) && recibido >= Total
            ? FormatoCop(recibido - Total)
            : "—";
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (_registrando || _pos is not PosService pos)
            return;

        OcultarEstado();
        bool eraPrestamo = EsPrestamo;
        Window? ventana = Window.GetWindow(this);
        ComprobantePos? comprobante = null;
        try
        {
            var operacion = PrepararOperacion(pos);
            _registrando = true;
            Workspace.IsEnabled = false;
            ActualizarResumen();

            comprobante = await Task.Run(operacion);
            LimpiarOperacion(eraPrestamo);
            string mensaje = $"{comprobante.Concepto} · {FormatoCop(comprobante.Total)}";
            MostrarEstado(mensaje, false);

            try
            {
                if (_actualizar is not null)
                    await _actualizar();
            }
            catch (Exception)
            {
                MostrarEstado($"{mensaje}. La operación se registró, pero no se pudo actualizar el catálogo.", false);
            }

            if (ventana is { IsVisible: true })
                ComprobanteWindow.Mostrar(ventana, comprobante);
        }
        catch (Exception) when (comprobante is not null)
        {
            MostrarEstado($"Operación registrada. Consulta el comprobante {comprobante.Id} en el historial.", false);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException
            or StockInsuficienteException or LimitePrestamosException or LibroNoEncontradoException)
        {
            MostrarEstado(ex.Message, true);
        }
        catch (Exception)
        {
            MostrarEstado("No se pudo confirmar la operación. Consulta el historial antes de volver a registrarla.", true);
        }
        finally
        {
            _registrando = false;
            Workspace.IsEnabled = true;
            ActualizarResumen();
        }
    }

    private Func<ComprobantePos> PrepararOperacion(PosService pos)
    {
        if (ObtenerPendiente() is string pendiente)
            throw new InvalidOperationException(pendiente);

        var pago = PagoSeleccionado!;
        string? referencia = pago.Metodo == MetodoPago.Efectivo ? null : ReferenceInput.Text.Trim();
        string operador = _operador;
        if (!EsPrestamo)
        {
            var lineas = _carrito.Select(item => item.Linea).ToArray();
            return () => pos.Vender(lineas, pago.Metodo, referencia, operador);
        }

        Libro libro = LibroSeleccionado!;
        string documento = ReaderDocumentInput.Text.Trim();
        string nombre = ReaderNameInput.Text.Trim();
        LeerDias(out int dias);
        int libroId = libro.Id;
        decimal precio = libro.PrecioPrestamo;
        return () => pos.Prestar(libroId, documento, nombre, dias, pago.Metodo, referencia, operador, precio);
    }

    private void LimpiarOperacion(bool eraPrestamo)
    {
        if (eraPrestamo)
        {
            ReaderNameInput.Clear();
            ReaderDocumentInput.Clear();
            LoanDaysInput.Text = "7";
            BooksGrid.SelectedIndex = -1;
        }
        else
        {
            _carrito.Clear();
            QuantityInput.Text = "1";
        }

        CashReceivedInput.Clear();
        ReferenceInput.Clear();
    }

    private void MostrarEstado(string texto, bool error)
    {
        StatusMessage.Text = texto;
        StatusMessage.Foreground = error ? Brushes.DarkRed : Brushes.DarkGreen;
        StatusMessage.Visibility = Visibility.Visible;
        MostrarTransicion(StatusMessage);
    }

    private void OcultarEstado() => StatusMessage.Visibility = Visibility.Collapsed;

    private static bool CampoCompleto(string valor) => !string.IsNullOrWhiteSpace(valor) && !valor.Any(char.IsControl);

    private static bool UsarAnimacion => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    private static void MostrarTransicion(FrameworkElement elemento)
    {
        if (elemento.IsLoaded && UsarAnimacion)
            elemento.BeginAnimation(OpacityProperty, CrearTransicion(0.62, 1));
    }

    private static DoubleAnimation CrearTransicion(double inicio, double fin) => new(inicio, fin, TimeSpan.FromMilliseconds(140))
    {
        FillBehavior = FillBehavior.Stop,
        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
    };

    private static bool Coincide(string texto, string consulta) => CulturaCop.CompareInfo.IndexOf(
        texto, consulta, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static string FormatoCop(decimal valor) =>
        $"{valor.ToString(valor == decimal.Truncate(valor) ? "N0" : "N2", CulturaCop)} COP";

    private sealed record OpcionPago(MetodoPago Metodo, string Etiqueta);
    private sealed record ItemCatalogo(Libro Libro, string Precio)
    {
        public bool Agotado => Libro.Unidades <= 0;
        public bool PocasUnidades => Libro.Unidades is > 0 and <= 2;
        public string TextoStock => Agotado ? "Agotado" : $"{Libro.Unidades} disp.";
    }

    private sealed class ItemCarrito(LineaVenta linea, string titulo) : INotifyPropertyChanged
    {
        private bool _puedeAumentar;

        public event PropertyChangedEventHandler? PropertyChanged;
        public LineaVenta Linea { get; private set; } = linea;
        public string Titulo { get; } = titulo;
        public int Cantidad => Linea.Cantidad;
        public decimal Subtotal => Linea.Cantidad * Linea.PrecioUnitario;
        public string Importe => FormatoCop(Subtotal);
        public string NombreReducir => $"Reducir cantidad de {Titulo}";
        public string NombreAumentar => $"Aumentar cantidad de {Titulo}";

        public bool PuedeAumentar
        {
            get => _puedeAumentar;
            set
            {
                if (_puedeAumentar == value)
                    return;
                _puedeAumentar = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PuedeAumentar)));
            }
        }

        public void CambiarCantidad(int cantidad)
        {
            Linea = Linea with { Cantidad = cantidad };
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cantidad)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Importe)));
        }
    }
}
