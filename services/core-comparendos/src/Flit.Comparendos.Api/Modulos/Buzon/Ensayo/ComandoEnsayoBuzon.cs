using System.Globalization;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Platform.Sdk.IaConsumo;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Flit.Comparendos.Api.Modulos.Buzon.Ensayo;

/// <summary>
/// HU #15048: <c>dotnet run --project src/Flit.Comparendos.Api -- ensayo-buzon [--dias 7] [--max 300] [--salida carpeta]</c>.
/// Arma los servicios con la misma configuración del servicio (variables Comparendos__Buzon__*, ConnectionStrings__Servicio,
/// Comparendos__Ocr__ApiKey) pero NO arranca el servidor, NO migra y NO corre trabajos. Con credenciales lee el buzón
/// configurado; sin ellas, las muestras anonimizadas. Escribe el reporte (JSON + Markdown) en la carpeta de salida.
/// Lo lanza una persona en su equipo: las claves las pone ella en su entorno; el comando nunca las imprime.
/// </summary>
public static class ComandoEnsayoBuzon
{
    public const string Nombre = "ensayo-buzon";

    public static async Task<int> EjecutarAsync(string[] args, TextWriter salida, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(salida);
        if (!Interpretar(args, out var opciones, out var carpeta, out var produccion, out var error))
        {
            await salida.WriteLineAsync($"{error}\nUso: ensayo-buzon [--dias 1-60] [--max 1-2000] [--salida carpeta] [--con-enlaces] [--produccion] [--perfil-no-deseado] [--sin-pdf] [--max-lecturas-ia 0-1000]").ConfigureAwait(false);
            return 2;
        }

        await using var app = Program.Build([], b =>
        {
            // El ensayo no arranca el servidor, no usa el bus ni la plataforma y nunca guarda archivos: lo que el servicio exige
            // para arrancar se rellena con valores inertes SOLO si falta (lo configurado manda, salvo el almacén y los trabajos).
            var faltantes = new Dictionary<string, string?>
            {
                ["Platform:ServiceClient:ClientSecret"] = "ensayo",
                ["Platform:ServiceClient:TokenEndpoint"] = "http://127.0.0.1:9/ensayo",
                ["Platform:Auth:JwksUri"] = "http://127.0.0.1:9/ensayo",
                ["Platform:Auth:Issuers:0"] = "http://127.0.0.1:9/ensayo",
                ["Platform:Messaging:ConnectionString"] = "amqp://ensayo:ensayo@127.0.0.1:9/",
                [ServicioSettings.GrpcPortKey] = "59999",
            }.Where(kv => string.IsNullOrWhiteSpace(b.Configuration[kv.Key])).ToDictionary();
            faltantes["Comparendos:Archivos:GuardarEnBase"] = "true";
            faltantes["Comparendos:Trabajos:Habilitados"] = "false";
            faltantes["Comparendos:Plataforma:RegistrarManifiesto"] = "false";
            b.Configuration.AddInMemoryCollection(faltantes);
        }, reemplazos: s =>
        {
            // El ensayo no deja rastro en la base: tampoco el registro de consumo de la lectura (se informa en el reporte).
            s.RemoveAll<IIaConsumoRegistrador>();
            s.AddSingleton<IIaConsumoRegistrador>(NullIaConsumoRegistrador.Instancia);
        });
        var buzonOpciones = app.Services.GetRequiredService<OpcionesBuzon>();
        IBuzonCorreo buzon;
        string origen;
        if (buzonOpciones.TieneCredenciales && buzonOpciones.EsBuzonProduccionSinPermiso && !produccion)
        {
            // JULES: el buzón de PDN solo se lee si quien lanza el ensayo lo pide a propósito.
            await salida.WriteLineAsync($"La dirección configurada es el buzón de producción ({OpcionesBuzon.BuzonProduccion}). Para ensayar contra él agregue --produccion (todo) o configure Comparendos__Buzon__SoloRemitentes__0 (solo esos remitentes).").ConfigureAwait(false);
            return 2;
        }

        if (buzonOpciones.TieneCredenciales)
        {
            // Lectura de solo GET; la ventana es la del ensayo y se leen las páginas que hagan falta para --max.
            var ventana = new OpcionesBuzon
            {
                TenantId = buzonOpciones.TenantId, ClientId = buzonOpciones.ClientId, ClientSecret = buzonOpciones.ClientSecret,
                CertificadoBase64 = buzonOpciones.CertificadoBase64, CertificadoClave = buzonOpciones.CertificadoClave, Buzon = buzonOpciones.Buzon,
                // Por carpeta que se lee (las excluidas no se recorren): hasta 5.000 correos cada una.
                DiasIniciales = opciones.Dias, PaginasPorLectura = 100,
            };
            buzon = new BuzonGraph(app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(BuzonGraph.HttpClientName),
                app.Services.GetRequiredService<TokenGraph>(), ventana, app.Services.GetRequiredService<TimeProvider>(),
                new FiltroPrevioBuzon(buzonOpciones)); // solo ruido: lo ya guardado se sigue evaluando
            origen = "buzón real";
        }
        else
        {
            buzon = string.IsNullOrWhiteSpace(buzonOpciones.CarpetaMuestras)
                ? BuzonSimulado.DesdeMuestrasIncrustadas()
                : BuzonSimulado.DesdeCarpeta(buzonOpciones.CarpetaMuestras);
            origen = "muestras (sin credenciales del buzón)";
        }

        await using var scope = app.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var ensayo = new EnsayoBuzon(sp.GetRequiredService<ComparendosDb>(), buzon, sp.GetRequiredService<IClasificadorCorreo>(),
            sp.GetRequiredService<AsociadorRespuesta>(), sp.GetRequiredService<ILectorRespuestaDp>(), sp.GetRequiredService<Reloj>(), buzonOpciones);
        await salida.WriteLineAsync($"Ensayo del buzón ({origen}), últimos {opciones.Dias} días. No se guarda nada.").ConfigureAwait(false);
        if (buzonOpciones.Restringido)
            await salida.WriteLineAsync($"Modo restringido: solo se procesan {buzonOpciones.SoloRemitentes.Count(r => !string.IsNullOrWhiteSpace(r))} remitente(s) de la lista; el resto sale como ruido.").ConfigureAwait(false);
        await salida.WriteLineAsync(opciones.SinEnlaces
            ? "Sin enlaces (predeterminado): no se piden los enlaces de descarga del cuerpo; --con-enlaces los activa."
            : "Con enlaces: se piden los enlaces de descarga del cuerpo (el rastreador de quien envió lo cuenta como clic).").ConfigureAwait(false);
        var conLlave = !string.IsNullOrWhiteSpace(app.Configuration[$"{OpcionesAnthropic.Seccion}:ApiKey"]);
        await salida.WriteLineAsync(opciones.SinPdf
            ? "Sin PDF (--sin-pdf): no se llama al lector; solo clasificación, ruido y pistas del texto."
            : conLlave
            ? $"Los PDF se leen con el lector configurado (consume la llave de lectura; tope {opciones.MaxLecturasIa} lecturas, --max-lecturas-ia)."
            : sp.GetRequiredService<ILectorRespuestaDp>().Disponible ? "Lectura de PDF simulada (sin llave)." : "Sin llave de lectura: solo asunto y cuerpo.").ConfigureAwait(false);
        try
        {
            var reporte = await ensayo.EjecutarAsync(opciones, origen, string.IsNullOrWhiteSpace(buzonOpciones.Buzon) ? "(muestras)" : buzonOpciones.Buzon, ct).ConfigureAwait(false);
            var (json, md) = await EnsayoBuzon.EscribirAsync(reporte, carpeta, ct).ConfigureAwait(false);
            await salida.WriteLineAsync($"{reporte.Leidos} correos evaluados: {string.Join(", ", reporte.PorDecision.Select(kv => $"{kv.Key} = {kv.Value}"))}").ConfigureAwait(false);
            await salida.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"Lecturas de IA: {reporte.LecturasIa} (tope {reporte.MaxLecturasIa}, lectura de PDF: {reporte.LecturaPdf}) · correos que llegaron a la lectura: {reporte.CorreosLeidosConIa} · duración: {reporte.DuracionSegundos:0.0} s")).ConfigureAwait(false);
            if (reporte.SinIaPorTope > 0)
                await salida.WriteLineAsync($"Aviso: se llegó al tope de lecturas de IA; {reporte.SinIaPorTope} correos con PDF se evaluaron solo con el texto.").ConfigureAwait(false);
            foreach (var falla in reporte.Fallas)
                await salida.WriteLineAsync($"Aviso: una carpeta no se leyó completa: {falla}").ConfigureAwait(false);
            if (reporte.PerfilNoDeseado?.Nota is { } nota && nota.Contains("se cortó", StringComparison.Ordinal))
                await salida.WriteLineAsync($"Aviso: {nota}").ConfigureAwait(false);
            await salida.WriteLineAsync($"Reporte: {json}\nResumen: {md}").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Solo el tipo y un texto neutro: los mensajes del buzón o de la base pueden traer datos del correo.
            // Ronda 5: con el diagnóstico del lector (ruta saneada, código HTTP, tipo JSON), sin datos del correo.
            await salida.WriteLineAsync($"El ensayo falló ({LecturaBuzonDp.DetalleSeguro(ex)}): {LecturaBuzonDp.MotivoFalla(ex)}").ConfigureAwait(false);
            return 1;
        }
    }

    internal static bool Interpretar(string[] args, out OpcionesEnsayo opciones, out string carpeta, out bool produccion, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);
        var dias = 7;
        var max = 300;
        var sinEnlaces = true;
        var perfil = false;
        var sinPdf = false;
        var maxIa = 50;
        produccion = false;
        carpeta = Path.Combine(Directory.GetCurrentDirectory(), "ensayo-buzon");
        error = null;
        opciones = new OpcionesEnsayo();
        for (var i = 0; i < args.Length; i++)
        {
            var valor = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "--dias" when int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= 60:
                    dias = d;
                    i++;
                    break;
                case "--max" when int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 2000:
                    max = m;
                    i++;
                    break;
                case "--sin-enlaces":
                    sinEnlaces = true; // ya es lo predeterminado (ronda 5); se acepta por compatibilidad
                    break;
                case "--con-enlaces":
                    sinEnlaces = false;
                    break;
                case "--sin-pdf":
                    sinPdf = true;
                    break;
                case "--max-lecturas-ia" when int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var ia) && ia is >= 0 and <= 1000:
                    maxIa = ia;
                    i++;
                    break;
                case "--perfil-no-deseado":
                    perfil = true;
                    break;
                case "--produccion":
                    produccion = true;
                    break;
                case "--salida" when !string.IsNullOrWhiteSpace(valor):
                    carpeta = Path.GetFullPath(valor);
                    i++;
                    break;
                default:
                    error = $"Argumento no válido: {args[i]}";
                    return false;
            }
        }

        opciones = new OpcionesEnsayo(dias, max, sinEnlaces, perfil, sinPdf, maxIa);
        return true;
    }
}
