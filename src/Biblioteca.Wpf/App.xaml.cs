using System.Windows;
using BibliotecaV2.Application.Services;
using BibliotecaV2.Core.Entities;
using BibliotecaV2.Infrastructure.Data;
using BibliotecaV2.Infrastructure.Repositories;

namespace BibliotecaV2.Wpf;

public partial class App : System.Windows.Application
{
    private readonly Lazy<(AuthService Auth, PosService Pos, PersonalService Personal)> _servicios = new(CrearServicios);
    private bool _esquemaPreparado;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        MostrarAcceso();
    }

    private void MostrarAcceso()
    {
        var ventana = new LoginWindow(Autenticar);
        ventana.Closed += (_, _) =>
        {
            if (ventana.UsuarioAutenticado is { } usuario)
                MostrarBiblioteca(usuario);
            else
                Shutdown();
        };
        MainWindow = ventana;
        ventana.Show();
    }

    private Usuario Autenticar(string nombre, string contrasena)
    {
        var servicios = _servicios.Value;
        if (!_esquemaPreparado)
        {
            servicios.Pos.Inicializar();
            servicios.Personal.PrepararAdministradorInicial(
                Environment.GetEnvironmentVariable("BIBLIOTECA_ADMIN_USUARIO"),
                Environment.GetEnvironmentVariable("BIBLIOTECA_ADMIN_PASSWORD"));
            _esquemaPreparado = true;
        }

        return servicios.Auth.Login(nombre, contrasena);
    }

    private void MostrarBiblioteca(Usuario usuario)
    {
        var servicios = _servicios.Value;
        var ventana = new WorkspaceWindow(usuario, servicios.Pos, servicios.Personal);
        ventana.Closed += (_, _) =>
        {
            _servicios.Value.Auth.Logout();
            if (ventana.CerrarSesionSolicitado)
                MostrarAcceso();
            else
                Shutdown();
        };
        MainWindow = ventana;
        ventana.Show();
    }

    private static (AuthService, PosService, PersonalService) CrearServicios()
    {
        string conexion = MySqlConnectionSettings.ObtenerCadena();
        var usuarios = new MySqlUsuarioRepository(conexion);
        return (new AuthService(usuarios, new SessionService()), new PosService(conexion), new PersonalService(usuarios));
    }
}
