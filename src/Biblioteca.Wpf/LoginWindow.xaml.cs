using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Exceptions;
using MySqlConnector;

namespace BibliotecaV2.Wpf;

public partial class LoginWindow : Window
{
    private readonly Func<string, string, Usuario> _autenticar;
    private bool _autenticando;
    private bool _cerrada;

    public Usuario? UsuarioAutenticado { get; private set; }

    public LoginWindow(Func<string, string, Usuario> autenticar)
    {
        _autenticar = autenticar;
        InitializeComponent();
    }

    private static bool PermitirAnimacion => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    private void Login_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Login_Loaded;
        if (!PermitirAnimacion)
            return;

        var duracion = TimeSpan.FromMilliseconds(200);
        var transicion = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        LoginPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.75, 1, duracion)
        {
            EasingFunction = transicion,
            FillBehavior = FillBehavior.Stop
        });
        LoginOffset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duracion)
        {
            EasingFunction = transicion,
            FillBehavior = FillBehavior.Stop
        });
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        if (_autenticando)
            return;

        string nombre = UserNameInput.Text.Trim();
        string contrasena = PasswordInput.Password;

        if (nombre.Length == 0 || contrasena.Length == 0)
        {
            MostrarMensaje("Escribe tu usuario y contraseña para entrar.");
            if (nombre.Length == 0)
                UserNameInput.Focus();
            else
                PasswordInput.Focus();
            return;
        }

        _autenticando = true;
        FormFields.IsEnabled = false;
        SignInButton.IsEnabled = false;
        MostrarMensaje("Comprobando acceso…", error: false);

        Usuario? autenticado = null;
        try
        {
            autenticado = await Task.Run(() => _autenticar(nombre, contrasena));
        }
        catch (CredencialesInvalidasException)
        {
            PasswordInput.Clear();
            MostrarMensaje("Revisa el usuario y la contraseña de tu cuenta de personal.");
        }
        catch (MySqlException)
        {
            MostrarMensaje("No se pudo conectar o preparar la base de la biblioteca. Revisa la configuración de MySQL.");
        }
        catch (InvalidOperationException ex)
        {
            MostrarMensaje(ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or BCrypt.Net.SaltParseException)
        {
            MostrarMensaje("No se pudo comprobar el acceso. Revisa la configuración de la biblioteca.");
        }
        finally
        {
            _autenticando = false;
            FormFields.IsEnabled = true;
            SignInButton.IsEnabled = true;
            SignInProgress.IsIndeterminate = false;
            SignInProgress.Visibility = Visibility.Collapsed;
        }

        if (_cerrada)
            return;

        if (autenticado is null)
        {
            PasswordInput.Focus();
            return;
        }

        UsuarioAutenticado = autenticado;
        PasswordInput.Clear();
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _cerrada = true;
        SignInProgress.IsIndeterminate = false;
        base.OnClosed(e);
    }

    private void MostrarMensaje(string mensaje, bool error = true)
    {
        if (_cerrada)
            return;

        StatusMessage.Text = mensaje;
        StatusMessage.Foreground = (Brush)FindResource(error ? "ErrorInk" : "Pine");
        StatusPanel.Background = (Brush)FindResource(error ? "ErrorSurface" : "BusySurface");
        StatusPanel.BorderBrush = (Brush)FindResource(error ? "ErrorLine" : "BusyLine");
        StatusPanel.Visibility = Visibility.Visible;

        bool animarProgreso = !error && PermitirAnimacion;
        SignInProgress.IsIndeterminate = animarProgreso;
        SignInProgress.Visibility = animarProgreso ? Visibility.Visible : Visibility.Collapsed;
        UIElementAutomationPeer.CreatePeerForElement(StatusMessage)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
