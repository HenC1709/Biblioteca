using BibliotecaV2.Core.Entities;
using BibliotecaV2.Core.Enums;
using BibliotecaV2.Core.Exceptions;
using BibliotecaV2.Core.Interfaces;

namespace BibliotecaV2.Application.Services
{
    public class AuthService
    {
        private readonly IUsuarioRepository _usuarioRepo;
        private readonly ISessionService _session;

        public AuthService(IUsuarioRepository usuarioRepo, ISessionService session)
        {
            _usuarioRepo = usuarioRepo;
            _session = session;
        }

        // Devuelve el usuario si las credenciales son válidas, lanza excepción si no
        public Usuario Login(string nombre, string password)
        {
            var usuario = _usuarioRepo.ObtenerPorNombre(nombre)
                ?? throw new CredencialesInvalidasException();

            bool passwordValida = BCrypt.Net.BCrypt.Verify(password, usuario.PasswordHash);
            if (!passwordValida || usuario.Rol is not (Rol.Bibliotecario or Rol.Admin))
                throw new CredencialesInvalidasException();

            _session.Login(usuario);
            return usuario;
        }

        public void Logout()
        {
            _session.Logout();
        }
    }
}
