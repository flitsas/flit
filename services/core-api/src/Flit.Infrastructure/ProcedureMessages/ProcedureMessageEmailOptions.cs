namespace Flit.Infrastructure.ProcedureMessages;

/// <summary>
/// Opciones operativas del worker de despacho de correos del muro de mensajes por trámite
/// (Épica #14775, HU 2.2, ADR-0091).
/// </summary>
public sealed class ProcedureMessageEmailOptions
{
    public const string SectionName = "ProcedureMessages:EmailDispatch";

    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 15;
    public int BatchSize { get; set; } = 25;
    public int MaxAttempts { get; set; } = 5;
    public int LeaseSeconds { get; set; } = 120;
}
