using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using MySqlConnector;

namespace BibliotecaV2.Wpf;

public partial class WorkspaceWindow : Window
{
    private static readonly CultureInfo CulturaColombia = CultureInfo.GetCultureInfo("es-CO");
    private readonly Usuario _usuario;
    private readonly PosService _pos;
    private readonly PersonalService _personal;
    private readonly SemaphoreSlim _recargas = new(1);
    private IReadOnlyList<Prestamo> _prestamos = [];
    private IReadOnlyList<ComprobantePos> _comprobantes = [];
    private bool _devolviendo;
    private bool _cerrada;

    public bool CerrarSesionSolicitado { get; private set; }

    public WorkspaceWindow(Usuario usuario, PosService pos, PersonalService personal)
    {
        _usuario = usuario;
        _pos = pos;
        _personal = personal;
        InitializeComponent();

        NombreSesion.Text = usuario.Nombre;
        NombreSesion.ToolTip = usuario.Nombre;
        PestanaPersonal.Visibility = EsAdmin ? Visibility.Visible : Visibility.Collapsed;
        Pestanas.SelectedIndex = 0;
        Pos.Configurar(pos, usuario.Nombre, ActualizarDatosAsync);
        Catalogo.Configurar(pos, ActualizarDatosAsync);
    }

    private bool EsAdmin => _usuario.Rol == Rol.Admin;

    private async void VentanaCargada(object sender, RoutedEventArgs e)
    {
        MovimientoVista.Entrar(SuperficiePrincipal, 5, 0.82);
        await ActualizarDatosAsync();
    }

    private void Pestanas_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && e.Source == Pestanas && Pestanas.Template.FindName("PART_SelectedContentHost", Pestanas) is FrameworkElement contenido)
            MovimientoVista.Entrar(contenido);
    }

    private async void Actualizar_Click(object sender, RoutedEventArgs e) => await ActualizarDatosAsync();

    private async Task ActualizarDatosAsync()
    {
        await _recargas.WaitAsync();
        try
        {
            if (_cerrada)
                return;

            BotonActualizar.IsEnabled = false;
            if (SystemParameters.ClientAreaAnimation)
            {
                ProgresoDatos.Visibility = Visibility.Visible;
                ProgresoDatos.IsIndeterminate = true;
            }
            EstadoGeneral.Text = "Actualizando catálogo y operaciones…";
            var datos = await Task.Run(() => (
                Libros: _pos.ObtenerLibros(),
                Prestamos: _pos.ObtenerPrestamos(),
                Comprobantes: _pos.ObtenerComprobantes(),
                Cuentas: EsAdmin ? _personal.ObtenerCuentas() : []));

            if (_cerrada)
                return;

            Pos.ActualizarLibros(datos.Libros);
            Catalogo.ActualizarLibros(datos.Libros);
            _prestamos = datos.Prestamos;
            _comprobantes = datos.Comprobantes;
            ActualizarPrestamos();
            ActualizarVentas();
            ActualizarPersonal(datos.Cuentas);
            EstadoGeneral.Text = $"{datos.Libros.Count} títulos en catálogo";
        }
        catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
        {
            if (!_cerrada)
                EstadoGeneral.Text = "No se pudieron actualizar los datos. Revisa MySQL y pulsa Actualizar.";
        }
        finally
        {
            ProgresoDatos.IsIndeterminate = false;
            ProgresoDatos.Visibility = Visibility.Collapsed;
            BotonActualizar.IsEnabled = true;
            _recargas.Release();
        }
    }

    private void FiltroPrestamos_Cambio(object sender, RoutedEventArgs e)
    {
        if (TablaPrestamos is not null)
            ActualizarPrestamos();
    }

    private void ActualizarPrestamos()
    {
        string filtro = FiltroPrestamos.Text.Trim();
        var filas = _prestamos.Select(CrearFilaPrestamo).Where(fila =>
            (filtro.Length == 0 || Coincide(fila.Lector, filtro) || Coincide(fila.Documento, filtro) || Coincide(fila.Titulo, filtro))
            && (EstadoPrestamoFiltro.SelectedIndex switch
            {
                1 => fila.Abierto,
                2 => fila.Vencido,
                3 => !fila.Abierto,
                _ => true
            })).ToList();

        Guid? seleccionado = (TablaPrestamos.SelectedItem as FilaPrestamo)?.Id;
        TablaPrestamos.ItemsSource = filas;
        TablaPrestamos.SelectedItem = filas.FirstOrDefault(fila => fila.Id == seleccionado);
        ConteoPrestamos.Text = filas.Count == 1 ? "1 préstamo" : $"{filas.Count} préstamos";
    }

    private static FilaPrestamo CrearFilaPrestamo(Prestamo prestamo)
    {
        bool abierto = prestamo.Estado is EstadoPrestamo.Activo or EstadoPrestamo.Vencido;
        bool vencido = abierto && (prestamo.Estado == EstadoPrestamo.Vencido || prestamo.FechaLimite < DateTime.Now);
        string estado = prestamo.Estado switch
        {
            EstadoPrestamo.ConMulta => "Devuelto con multa",
            EstadoPrestamo.Devuelto => "Devuelto",
            _ => vencido ? "Vencido" : "Activo"
        };
        string lector = string.IsNullOrWhiteSpace(prestamo.LectorNombre) ? prestamo.UsuarioNombre : prestamo.LectorNombre;
        return new FilaPrestamo(prestamo.Id, prestamo.TituloLibro, lector, prestamo.LectorDocumento ?? "",
            prestamo.FechaLimite, estado, prestamo.Tarifa, prestamo.Multa, abierto, vencido);
    }

    private void PrestamoSeleccionado(object sender, SelectionChangedEventArgs e)
    {
        if (RegistrarDevolucion is not null)
            RegistrarDevolucion.IsEnabled = !_devolviendo && TablaPrestamos.SelectedItem is FilaPrestamo { Abierto: true };
        if (GuardarPrestamo is not null)
            GuardarPrestamo.IsEnabled = ComprobanteSeleccionado("Préstamo") is not null;
        if (GuardarDevolucion is not null)
            GuardarDevolucion.IsEnabled = ComprobanteSeleccionado("Devolución") is not null;
    }

    private ComprobantePos? ComprobanteSeleccionado(string concepto) => TablaPrestamos.SelectedItem is FilaPrestamo prestamo
        ? _comprobantes.FirstOrDefault(comprobante => comprobante.PrestamoId == prestamo.Id && comprobante.Concepto == concepto)
        : null;

    private async void Devolver_Click(object sender, RoutedEventArgs e)
    {
        if (_devolviendo || TablaPrestamos.SelectedItem is not FilaPrestamo { Abierto: true } prestamo)
            return;

        if (!ConfirmacionWindow.Pedir(this, "Confirmar devolución",
            $"El ejemplar «{prestamo.Titulo}» volverá al inventario. Si corresponde, se calculará la multa por atraso.", "Registrar devolución"))
            return;

        _devolviendo = true;
        RegistrarDevolucion.IsEnabled = false;
        EstadoDevolucion.Text = "Registrando devolución…";
        ComprobantePos? comprobante = null;
        try
        {
            comprobante = await Task.Run(() => _pos.Devolver(prestamo.Id, _usuario.Nombre));
            EstadoDevolucion.Text = comprobante.Total > 0
                ? $"Devolución registrada. Multa calculada {Cop(comprobante.Total)}."
                : "Devolución registrada. El ejemplar vuelve al inventario.";
            await ActualizarDatosAsync();
        }
        catch (Exception ex) when (EsErrorOperativo(ex))
        {
            EstadoDevolucion.Text = MensajeError(ex);
        }
        finally
        {
            _devolviendo = false;
            RegistrarDevolucion.IsEnabled = TablaPrestamos.SelectedItem is FilaPrestamo { Abierto: true };
        }

        if (!_cerrada && comprobante is not null)
            ComprobanteWindow.Mostrar(this, comprobante);
    }

    private void GuardarDevolucion_Click(object sender, RoutedEventArgs e)
    {
        if (ComprobanteSeleccionado("Devolución") is { } comprobante)
            ComprobanteWindow.Mostrar(this, comprobante);
    }

    private void GuardarPrestamo_Click(object sender, RoutedEventArgs e)
    {
        if (ComprobanteSeleccionado("Préstamo") is { } comprobante)
            ComprobanteWindow.Mostrar(this, comprobante);
    }

    private void FiltroPago_Cambio(object sender, SelectionChangedEventArgs e)
    {
        if (TablaVentas is not null)
            ActualizarVentas();
    }

    private void ActualizarVentas()
    {
        MetodoPago? filtro = FiltroPago.SelectedIndex switch
        {
            1 => MetodoPago.Efectivo,
            2 => MetodoPago.Tarjeta,
            3 => MetodoPago.Addi,
            4 => MetodoPago.Sistecredito,
            _ => null
        };
        var ventas = _comprobantes.Where(venta => venta.Concepto == "Venta" && (filtro is null || venta.Metodo == filtro))
            .Select(venta => new FilaVenta(venta, NombrePago(venta.Metodo))).ToList();
        TablaVentas.ItemsSource = ventas;
        ResumenVentas.Text = $"{ventas.Count} ventas · {Cop(ventas.Sum(venta => venta.Total))}";
    }

    private void VentaSeleccionada(object sender, SelectionChangedEventArgs e)
    {
        if (GuardarVenta is not null)
            GuardarVenta.IsEnabled = TablaVentas.SelectedItem is FilaVenta;
    }

    private void GuardarVenta_Click(object sender, RoutedEventArgs e)
    {
        if (TablaVentas.SelectedItem is FilaVenta venta)
            ComprobanteWindow.Mostrar(this, venta.Comprobante);
    }

    private void ActualizarPersonal(IReadOnlyList<Usuario> cuentas)
    {
        if (!EsAdmin)
            return;

        string? anterior = (TablaPersonal.SelectedItem as FilaPersonal)?.Nombre;
        var filas = cuentas.OrderBy(usuario => usuario.Nombre).Select(usuario => new FilaPersonal(
            usuario.Nombre, usuario.Rol, usuario.FechaRegistro)).ToList();
        TablaPersonal.ItemsSource = filas;
        TablaPersonal.SelectedItem = filas.FirstOrDefault(cuenta => cuenta.Nombre == anterior);
    }

    private void PersonalSeleccionado(object sender, SelectionChangedEventArgs e)
    {
        if (TablaPersonal.SelectedItem is not FilaPersonal seleccionado || NombrePersonal is null)
            return;

        TituloPersonal.Text = "Cambiar rol";
        NombrePersonal.Text = seleccionado.Nombre;
        NombrePersonal.IsReadOnly = true;
        CamposContrasena.Visibility = Visibility.Collapsed;
        ContrasenaPersonal.Clear();
        RolPersonal.SelectedIndex = seleccionado.Rol == Rol.Admin ? 1 : 0;
        GuardarPersonal.Content = "Guardar rol";
        GuardarPersonal.IsEnabled = !string.Equals(seleccionado.Nombre, _usuario.Nombre, StringComparison.OrdinalIgnoreCase);
        MensajePersonal.Text = "";
    }

    private void NuevoPersonal_Click(object sender, RoutedEventArgs e)
    {
        TablaPersonal.SelectedItem = null;
        TituloPersonal.Text = "Crear cuenta";
        NombrePersonal.IsReadOnly = false;
        NombrePersonal.Clear();
        CamposContrasena.Visibility = Visibility.Visible;
        ContrasenaPersonal.Clear();
        RolPersonal.SelectedIndex = 0;
        GuardarPersonal.Content = "Crear cuenta";
        GuardarPersonal.IsEnabled = true;
        MensajePersonal.Text = "";
        NombrePersonal.Focus();
    }

    private async void GuardarPersonal_Click(object sender, RoutedEventArgs e)
    {
        if (!EsAdmin)
            return;

        string nombre = NombrePersonal.Text;
        string contrasena = ContrasenaPersonal.Password;
        Rol rol = RolPersonal.SelectedIndex == 1 ? Rol.Admin : Rol.Bibliotecario;
        var cuenta = TablaPersonal.SelectedItem as FilaPersonal;
        PersonalFormulario.IsEnabled = false;
        TablaPersonal.IsEnabled = false;
        try
        {
            string mensaje = await Task.Run(() =>
            {
                if (cuenta is not null)
                    return _personal.CambiarRol(_usuario.Nombre, cuenta.Nombre, rol) ? "Rol actualizado." : "La cuenta no cambió.";

                _personal.CrearPersonal(_usuario.Nombre, nombre, contrasena, rol);
                return "Cuenta de personal creada.";
            });
            ContrasenaPersonal.Clear();
            await ActualizarDatosAsync();
            MensajePersonal.Text = mensaje;
        }
        catch (Exception ex) when (EsErrorOperativo(ex))
        {
            MensajePersonal.Text = MensajeError(ex);
        }
        finally
        {
            PersonalFormulario.IsEnabled = true;
            TablaPersonal.IsEnabled = true;
        }
    }

    private void CerrarSesion_Click(object sender, RoutedEventArgs e)
    {
        CerrarSesionSolicitado = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cerrada = true;
        base.OnClosed(e);
    }

    private static bool Coincide(string texto, string filtro) => CulturaColombia.CompareInfo.IndexOf(
        texto, filtro, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static bool EsErrorOperativo(Exception ex) => ex is MySqlException or ArgumentException or InvalidOperationException
        or UnauthorizedAccessException or KeyNotFoundException;

    private static string MensajeError(Exception ex) => ex is MySqlException
        ? "No se pudo completar la operación en MySQL. Actualiza para comprobar el estado."
        : ex.Message;

    private static string NombrePago(MetodoPago? metodo) => metodo switch
    {
        MetodoPago.Sistecredito => "Sistecrédito",
        null => "—",
        _ => metodo.ToString()!
    };

    private static string Cop(decimal valor) =>
        $"{valor.ToString(valor == decimal.Truncate(valor) ? "N0" : "N2", CulturaColombia)} COP";

    private sealed record FilaPrestamo(Guid Id, string Titulo, string Lector, string Documento, DateTime Vence,
        string Estado, decimal Tarifa, decimal Multa, bool Abierto, bool Vencido);

    private sealed record FilaVenta(ComprobantePos Comprobante, string Pago)
    {
        public DateTime Fecha => Comprobante.Fecha;
        public string Detalle => Comprobante.Detalle;
        public string? Referencia => Comprobante.Referencia;
        public string Operador => Comprobante.Operador;
        public decimal Total => Comprobante.Total;
    }

    private sealed record FilaPersonal(string Nombre, Rol Rol, DateTime Fecha)
    {
        public string Acceso => Rol switch
        {
            Rol.Admin => "Administrador",
            Rol.Bibliotecario => "Bibliotecario",
            _ => "Sin acceso"
        };
    }
}
