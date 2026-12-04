# BibliotecaV2

Aplicación de escritorio para gestionar el catálogo, las ventas y los préstamos de una biblioteca. El personal inicia sesión en WPF y trabaja con un inventario compartido en MySQL.

## Funciones

- **Catálogo** con búsqueda por título, autor o ISBN, consulta de existencias y edición de precios en pesos colombianos. Los títulos nuevos reciben su stock inicial al crearse. **Consultar portada** busca por ISBN en Open Library.
- **Ventas** con carrito de varios libros, cantidades, total y cambio en efectivo. Se pueden registrar pagos aprobados en efectivo, tarjeta, Addi o Sistecrédito.
- **Préstamos** por nombre y documento del lector, con un plazo de 1 a 30 días y hasta tres préstamos abiertos por lector. Se admiten efectivo y transferencia.
- **Devoluciones** con reposición de existencias y cálculo de la multa de 1.000 COP por día completo de atraso.
- **Comprobantes** con vista previa de rollo térmico de 80 mm para ventas, préstamos y devoluciones. Se pueden volver a abrir desde los historiales y guardar como TXT o PNG.
- **Personal** con acceso para bibliotecarios y administradores. Los administradores pueden crear cuentas y cambiar roles desde WPF. Los lectores se identifican al registrar el préstamo.

En el POS puedes usar **F2** o **Ctrl+F** para buscar. Las flechas recorren los resultados y **Enter** agrega el ejemplar a la venta o pasa al formulario de préstamo. El registro se confirma con su botón.

Para tarjeta, Addi, Sistecrédito y transferencia, registra la referencia de la operación aprobada en la terminal o plataforma correspondiente. Cada referencia se puede registrar una sola vez por método de pago. Los libros sin precio configurado empiezan en 45.000 COP de venta y 6.000 COP por préstamo. Los dos importes son editables por título. La tarifa de préstamo cubre todo el plazo elegido.

## Ejecutar en Windows

Instala el SDK de .NET 10 y crea el esquema `biblioteca_v2` en un servidor MySQL. La [guía de persistencia](docs/persistencia-mysql.md) contiene el SQL para crearlo y detalla la configuración.

Ejecuta estos comandos desde PowerShell 7.2 o superior en la raíz del repositorio.

```powershell
$env:BIBLIOTECA_DB_PASS = Read-Host -MaskInput 'Contraseña de MySQL'
dotnet run --project .\src\Biblioteca.Wpf\Biblioteca.Wpf.csproj
```

Al intentar iniciar sesión por primera vez, WPF prepara las tablas InnoDB del esquema seleccionado. Los valores locales son `localhost:3306`, `biblioteca_v2` y `root`. Para otra cuenta, puerto o esquema, usa `BIBLIOTECA_DB_CONN`.

Si la base ya tiene una cuenta de personal, entra con sus credenciales. Para crear el primer administrador en una base sin administradores, define estas variables antes de abrir WPF e inicia sesión con la cuenta que elegiste.

```powershell
$env:BIBLIOTECA_ADMIN_USUARIO = 'nombre.del.administrador'
$env:BIBLIOTECA_ADMIN_PASSWORD = Read-Host -MaskInput 'Contraseña inicial'
dotnet run --project .\src\Biblioteca.Wpf\Biblioteca.Wpf.csproj
Remove-Item Env:BIBLIOTECA_ADMIN_USUARIO, Env:BIBLIOTECA_ADMIN_PASSWORD
```

## Proyectos y pruebas

| Ubicación | Contenido |
| --- | --- |
| `src/Biblioteca.Wpf` | Cliente de escritorio y punto de entrada de la solución |
| `src/Biblioteca.Shared` | Biblioteca .NET 10 que compila `Core`, `Application` e `Infrastructure`. Usa MySqlConnector y BCrypt.Net-Next |
| `tests/Biblioteca.Tests` | Pruebas de autenticación y reglas del POS, e integración opcional con MySQL |

```powershell
dotnet build .\BibliotecaV1.sln
dotnet test .\BibliotecaV1.sln -m:1
```

La integración se configura mediante `BIBLIOTECA_TEST_MYSQL` y un esquema local desechable. Consulta la [guía de MySQL](docs/persistencia-mysql.md#pruebas-de-integración) para prepararlo.

## Autor

Desarrollado por **Henry Cuellar**. [GitHub - Biblioteca](https://github.com/HenC1709/Biblioteca)
