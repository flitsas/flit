namespace Flit.Tramites.Domain.Entities.EnvioOtMasivo;

/// <summary>Estado del lote de cambio masivo asignado → entregado (HU #14910).</summary>
public static class EnvioOtMasivoEstado
{
    public const string EnCola = "en_cola";
    public const string EnProceso = "en_proceso";
    public const string Terminado = "terminado";
}

/// <summary>Origen del lote: usuario de compañía o Super Admin (puede abarcar varias compañías).</summary>
public static class EnvioOtMasivoOrigen
{
    public const string Tramites = "tramites";
    public const string SuperAdmin = "superadmin";
}

/// <summary>Resultado de un ítem del lote (HU #14910).</summary>
public static class EnvioOtMasivoResultado
{
    public const string Pendiente = "pendiente";
    public const string Entregado = "entregado";
    public const string EntregadoAdvertencia = "entregado_advertencia";
    public const string Fallido = "fallido";
    public const string Omitido = "omitido";

    public static readonly IReadOnlyList<string> Todos =
        [Pendiente, Entregado, EntregadoAdvertencia, Fallido, Omitido];
}

/// <summary>
/// Cabecera de un lote de «Enviar al OT» masivo (HU #14910) — <c>tramites.envio_ot_masivo_lotes</c>.
/// <see cref="Clave"/> (p. ej. <c>LT-0042</c>, la genera FLITO y nunca se reutiliza) es la clave de idempotencia
/// GLOBAL: <c>UNIQUE (clave)</c>. Origen <c>superadmin</c> (precedente ADR-0070): <see cref="TenantId"/> es NULL y el lote
/// puede abarcar varias compañías (cada ítem guarda el tenant de su trámite); <see cref="ScopeTenantId"/> = X-Tenant-Id
/// con el que se acotó.
/// </summary>
public sealed class EnvioOtMasivoLote
{
    public Guid Id { get; set; }

    /// <summary>Compañía del lote. NULL si y solo si <see cref="Origen"/> = <c>superadmin</c>.</summary>
    public Guid? TenantId { get; set; }

    /// <summary>Uno de <see cref="EnvioOtMasivoOrigen"/>.</summary>
    public string Origen { get; set; } = EnvioOtMasivoOrigen.Tramites;

    /// <summary>Origen superadmin: compañía a la que se acotó con X-Tenant-Id (NULL = sin acotar).</summary>
    public Guid? ScopeTenantId { get; set; }

    public string Clave { get; set; } = string.Empty;
    public string Destino { get; set; } = "entregado";

    /// <summary>Uno de <see cref="EnvioOtMasivoEstado"/>.</summary>
    public string Estado { get; set; } = EnvioOtMasivoEstado.EnCola;

    public int Total { get; set; }

    /// <summary>Ítems que quedaron <c>pendiente</c> al crear (veredicto <c>listo</c>). Los demás nacieron <c>omitido</c>.</summary>
    public int Listos { get; set; }

    /// <summary>Usuario que creó el lote: es el <c>changedBy</c> de cada transición.</summary>
    public Guid CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>Último avance (ítem resuelto o lote reclamado): base para reclamar lotes huérfanos.</summary>
    public DateTimeOffset? LastProgressAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
    public long RowVersion { get; set; }

    public ICollection<EnvioOtMasivoItem> Items { get; set; } = [];
}

/// <summary>Ítem de un lote — <c>tramites.envio_ot_masivo_items</c>.</summary>
public sealed class EnvioOtMasivoItem
{
    public Guid Id { get; set; }
    public Guid LoteId { get; set; }

    /// <summary>Compañía DUEÑA del trámite (la que usa el worker). NULL si el trámite no se resolvió dentro del alcance (no_encontrado).</summary>
    public Guid? TenantId { get; set; }

    /// <summary>Línea del texto pegado (la cabecera es la 1; el primer ítem es la 2).</summary>
    public int Linea { get; set; }

    public Guid ProcedureInstanceId { get; set; }
    public string Radicado { get; set; } = string.Empty;

    /// <summary>Uno de <see cref="EnvioOtMasivoResultado"/>.</summary>
    public string Resultado { get; set; } = EnvioOtMasivoResultado.Pendiente;

    /// <summary>Código estable: veredicto (omitido) o error (fallido) o <c>soat_no_vigente_advertencia</c>.</summary>
    public string? Codigo { get; set; }

    public string? Detalle { get; set; }
    public DateTimeOffset? ProcesadoEn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long RowVersion { get; set; }
}
