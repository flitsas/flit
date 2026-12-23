using System.Globalization;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

/// <summary>Lo que registra una persona cuando radica por fuera de FLIT: el día, el número que le dieron, por dónde y la constancia.</summary>
internal sealed record DatosRadicacion(DateOnly Fecha, string RadicadoOrganismo, CanalRadicacionDp Medio, IFormFile Soporte)
{
    public const int MaximoRadicado = 60;

    /// <summary>Por dónde se puede radicar a mano. El correo no: ese lo manda FLIT.</summary>
    private static readonly CanalRadicacionDp[] Medios = [CanalRadicacionDp.Portal, CanalRadicacionDp.Presencial, CanalRadicacionDp.CorreoCertificado];

    /// <summary>Formulario: <c>fecha</c>, <c>radicadoOrganismo</c>, <c>medio</c> y <c>soporte</c>.</summary>
    public static async Task<DatosRadicacion> DeAsync(HttpRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasFormContentType)
            throw new ReglaException("FORMULARIO_REQUERIDO", "Envía los datos de la radicación en un formulario.");
        var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
        if (!DateOnly.TryParseExact(form["fecha"].ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
            throw new ReglaException("FECHA_INVALIDA", "Escribe la fecha en que se radicó.");
        var medio = form["medio"].ToString();
        if (Medios.All(m => m.ToString() != medio))
            throw new ReglaException("MEDIO_INVALIDO", "Indica si se radicó en el portal, en la ventanilla o por correo certificado.");
        var radicado = form["radicadoOrganismo"].ToString().Trim();
        if (radicado.Length is 0 or > MaximoRadicado)
            throw new ReglaException("RADICADO_ORGANISMO_REQUERIDO", $"Escribe el número de radicado que dio el organismo (hasta {MaximoRadicado} caracteres).");
        // Desde ese día corre el plazo del organismo y la insistencia lo afirma: tiene que haber con qué probarlo.
        var soporte = form.Files.GetFile("soporte") ?? throw new ReglaException("SOPORTE_REQUERIDO", "Adjunta la constancia de la radicación (PDF, JPG o PNG).");
        return new DatosRadicacion(fecha, radicado, Enum.Parse<CanalRadicacionDp>(medio), soporte);
    }

    /// <param name="hechaEn">Cuándo se armó la carta: antes de ese día no se pudo radicar.</param>
    public void ExigirFecha(DateTimeOffset hechaEn, DateOnly hoy)
    {
        if (Fecha > hoy || Fecha < ColombiaTime.DayOf(hechaEn))
            throw new ReglaException("FECHA_INVALIDA", "La fecha de radicación debe estar entre el día en que se armó la carta y hoy.");
    }

    public string PorDonde => Medio switch
    {
        CanalRadicacionDp.Portal => "en el portal del organismo",
        CanalRadicacionDp.Presencial => "en la ventanilla del organismo",
        _ => "por correo certificado",
    };
}

/// <summary>DP 2.0: lo que hace una persona con una carta que FLIT no pudo entregar: decir que la radicó, o descartarla.</summary>
public sealed class RadicacionCartas(ComparendosDb db, EstadosCarta estados, RegistroArchivos archivos, Auditoria auditoria, Reloj reloj)
{
    public const int MaximoMotivo = 200;

    /// <summary>La carta pasa a «Enviada» con la fecha en que se radicó, y desde ahí corre el plazo de todos sus comparendos.</summary>
    internal async Task RadicarAsync(Guid tenantId, Guid cartaId, DatosRadicacion d, Actor actor, CancellationToken ct)
    {
        var carta = await db.CartasDp.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cartaId && c.TenantId == tenantId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
        ExigirPorRadicar(carta);
        d.ExigirFecha(carta.CreadoEn, reloj.Hoy);
        var soporte = await archivos.SubirAsync(tenantId, "radicacion_dp", d.Soporte, RegistroArchivos.Documentos, ct, actor.UsuarioId).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await ConLaCartaAsync(tenantId, cartaId, async x =>
        {
            // Con el candado puesto: dos personas no la radican dos veces.
            ExigirPorRadicar(x.Carta);
            // El canal queda con el medio que se usó de verdad: el organismo puede tener portal y recibirla en la ventanilla.
            (x.Carta.Canal, x.Carta.RadicadoOrganismo, x.Carta.SoporteRadicacionArchivoId, x.Carta.RadicadaPor) = (d.Medio, d.RadicadoOrganismo, soporte, actor.UsuarioId);
            foreach (var (dp, _) in x.Renglones)
                dp.RadicadoOrganismo = d.RadicadoOrganismo;
            await estados.EnviadaAsync(x, d.Fecha, TipoEventoTimeline.DpRadicado,
                $"Derecho de petición {x.Carta.Radicado} radicado {d.PorDonde} el {d.Fecha:yyyy-MM-dd} con el número {d.RadicadoOrganismo}{(x.Carta.Total > 1 ? $", en una carta con {x.Carta.Total} comparendos" : string.Empty)}.",
                actor, new { x.Carta.Radicado, d.RadicadoOrganismo, medio = d.Medio.ToString(), d.Fecha }, ct).ConfigureAwait(false);
        }, actor, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Suelta los comparendos de una carta que nunca llegó al organismo. La carta queda para consultarla; sus derechos de petición se
    /// borran, porque un comparendo solo admite uno.
    /// </summary>
    internal Task DescartarAsync(Guid tenantId, Guid cartaId, string? motivo, Actor actor, CancellationToken ct)
    {
        motivo = motivo?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > MaximoMotivo)
            throw new ReglaException("MOTIVO_REQUERIDO", $"Escribe por qué se descarta (hasta {MaximoMotivo} caracteres).");
        return ConLaCartaAsync(tenantId, cartaId, async x =>
        {
            if (x.Carta.Estado is not (EstadoCartaDp.EnvioFallido or EstadoCartaDp.PorRadicar))
                throw ReglaException.Conflicto("CARTA_NO_DESCARTABLE", "Solo se descarta una carta que no llegó al organismo: con el envío fallido o por radicar.");
            // Falló con el organismo, pero puede quedar una copia en cola, o uno que alguien acaba de reintentar en el Centro de Mensajes.
            if (await db.Comunicaciones.AnyAsync(m => m.TenantId == tenantId && m.CartaId == cartaId && m.Estado == EstadoComunicacion.Pendiente, ct).ConfigureAwait(false))
                throw ReglaException.Conflicto("CORREO_EN_COLA", "Todavía hay un correo de esta carta por salir. Espera unos minutos y vuelve a intentarlo.");
            var suyos = x.Renglones.Select(r => r.Dp.Id).ToList();
            if (await db.CorreosEntrantes.AnyAsync(m => m.CartaId == cartaId || (m.DerechoPeticionId != null && suyos.Contains(m.DerechoPeticionId.Value)), ct).ConfigureAwait(false))
                throw ReglaException.Conflicto("CARTA_CON_RESPUESTA", "Hay un correo del organismo asociado a esta carta: puede que sí la haya recibido. Si no es de esta carta, quítale la asociación y vuelve a intentarlo.");

            auditoria.Registrar(tenantId, "carta_dp", cartaId, "DESCARTAR",
                new CambioCampo("estado", x.Carta.Estado.ToString(), nameof(EstadoCartaDp.Descartada)), new CambioCampo("motivo", x.Carta.MotivoFallo, motivo),
                new CambioCampo("comparendos", string.Join(", ", x.Renglones.Select(r => r.Comparendo.Numero)), null));
            estados.Descartada(x, motivo, actor);
        }, actor, ct);
    }

    /// <summary>Abre la carta con candado, hace el cambio y guarda, todo junto.</summary>
    private Task ConLaCartaAsync(Guid tenantId, Guid cartaId, Func<CartaAbierta, Task> cambio, Actor actor, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var x = await estados.AbrirAsync(tenantId, cartaId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La carta");
            await cambio(x).ConfigureAwait(false);
            (x.Carta.ActualizadoEn, x.Carta.ActualizadoPor) = (reloj.Ahora, actor.UsuarioId);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
        });

    private static void ExigirPorRadicar(CartaDp carta)
    {
        if (carta.Estado != EstadoCartaDp.PorRadicar)
            throw ReglaException.Conflicto("CARTA_NO_RADICABLE", carta.Estado == EstadoCartaDp.Enviada ? "Esta carta ya está radicada." : "Solo se registra la radicación de una carta que está por radicar.");
    }
}
