# Persistencia MySQL de BibliotecaV2

## Preparar la base de datos

Crea el esquema en MySQL antes de abrir la aplicación.

```sql
CREATE DATABASE IF NOT EXISTS biblioteca_v2
    CHARACTER SET utf8mb4
    COLLATE utf8mb4_unicode_ci;
```

WPF se conecta al primer intento de iniciar sesión. La cuenta MySQL debe poder consultar, crear y modificar tablas e índices en el esquema configurado, además de leer y guardar los datos de la aplicación. Las tablas de la biblioteca usan InnoDB.

| Variable de entorno | Uso |
| --- | --- |
| `BIBLIOTECA_DB_PASS` | Contraseña para la configuración local `localhost:3306`, esquema `biblioteca_v2` y usuario `root`. |
| `BIBLIOTECA_DB_CONN` | Sobrescribe los valores de conexión. Acepta los campos `Server`, `Port`, `Database`, `User` y `Password`. |
| `BIBLIOTECA_ADMIN_USUARIO` y `BIBLIOTECA_ADMIN_PASSWORD` | Crean el administrador inicial si el esquema aún carece de una cuenta con ese rol. La contraseña debe tener al menos ocho caracteres y un máximo de 72 bytes UTF-8. |

Configura otra cuenta de MySQL con estos comandos de PowerShell 7.2 o superior.

```powershell
$env:BIBLIOTECA_DB_PASS = Read-Host -MaskInput 'Contraseña de MySQL'
$env:BIBLIOTECA_DB_CONN = 'Server=localhost;Port=3306;Database=biblioteca_v2;User=biblioteca;'
dotnet run --project .\src\Biblioteca.Wpf\Biblioteca.Wpf.csproj
```

La aplicación verifica el hash BCrypt de las cuentas de personal. Los códigos históricos de `usuarios.rol` siguen siendo `1` para bibliotecario y `2` para administrador. Los registros con `rol = 0` se conservan con sus préstamos asociados y carecen de acceso hasta recibir un rol de personal.

## Tablas y datos existentes

[MySqlPosSchema.cs](../src/Infrastructure/Data/MySqlPosSchema.cs) prepara las tablas base `libros`, `usuarios` y `prestamos` si faltan. Conserva sus filas y relaciones, incluida la referencia histórica de `prestamos.usuario_nombre` a `usuarios.nombre`.

El [inicializador MySQL](../src/Infrastructure/Data/MySqlPosSchema.cs) también prepara cinco tablas del POS.

| Tabla | Datos |
| --- | --- |
| `libros_pos` | ISBN y precios de venta y préstamo, asociados a `libros.id`. El inventario común se guarda en `libros.unidades`. |
| `lectores_pos` | Documento y nombre del lector. |
| `prestamos_pos` | Identificación del lector, tarifa, medio de pago y multa, asociados al préstamo de la tabla base. |
| `comprobantes_pos` | Identificador, concepto, fecha, total, medio de pago, referencia, operador y detalle. |
| `lineas_venta_pos` | Libros, cantidades y precios unitarios asociados al comprobante de venta. |

El [script de 50 libros](../src/Infrastructure/Data/seed_libros.sql) se puede usar como catálogo de ejemplo después del primer arranque en una base de demostración. Su cláusula de actualización también escribe las existencias para los IDs que ya existan.

## Operaciones de caja

Una transacción registra cada venta, préstamo o devolución junto con su comprobante y la actualización del inventario. Las ventas guardan el precio unitario de cada línea y los préstamos su tarifa. Las devoluciones calculan la multa desde el vencimiento y dejan registrada la fecha de devolución.

Las operaciones en efectivo se registran con la referencia vacía. Para tarjeta, Addi, Sistecrédito y transferencia se requiere la referencia de un pago ya aprobado. La combinación de medio de pago y referencia es única, así que reutilizarla rechaza la operación. Si una instalación anterior ya contiene duplicados, la inicialización avisa para que se revise ese historial.

## Pruebas de integración

Crea un esquema vacío y desechable con prefijo `biblioteca_test_` en `localhost`, `127.0.0.1` o `::1`.

```sql
CREATE DATABASE biblioteca_test_local
    CHARACTER SET utf8mb4
    COLLATE utf8mb4_unicode_ci;
```

Configura una cadena de conexión de pruebas y ejecuta la solución desde la raíz.

```powershell
$testPassword = Read-Host -MaskInput 'Contraseña de MySQL de pruebas'
$env:BIBLIOTECA_TEST_MYSQL = "Server=localhost;Port=3306;Database=biblioteca_test_local;User=root;Password=$testPassword;"
dotnet test .\BibliotecaV1.sln -m:1
Remove-Item Env:BIBLIOTECA_TEST_MYSQL
Remove-Variable testPassword
```

La suite omite la integración si `BIBLIOTECA_TEST_MYSQL` está vacía. Las pruebas de integración preparan sus tablas y escriben datos en el esquema indicado. El comando también ejecuta las pruebas unitarias.
