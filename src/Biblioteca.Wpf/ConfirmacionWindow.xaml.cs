using System.Windows;

namespace BibliotecaV2.Wpf;

public partial class ConfirmacionWindow : Window
{
    private ConfirmacionWindow(Window propietario, string titulo, string mensaje, string accion)
    {
        InitializeComponent();
        Owner = propietario;
        Title = titulo;
        Encabezado.Text = titulo;
        Mensaje.Text = mensaje;
        Aceptar.Content = accion;
    }

    internal static bool Pedir(Window propietario, string titulo, string mensaje, string accion) =>
        new ConfirmacionWindow(propietario, titulo, mensaje, accion).ShowDialog() == true;

    private void VentanaCargada(object sender, RoutedEventArgs e)
    {
        Cancelar.Focus();
        MovimientoVista.Entrar(Tarjeta);
    }

    private void Aceptar_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
