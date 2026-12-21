using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Flit.Iruc.Tests.Apoyo;

/// <summary>Escenario de los envíos por correo (HUs #15172 a #15174): consumos de dos compañías y consultas guardadas.</summary>
public abstract class BaseEnvios : BaseConsulta
{
    protected const string PlacaA = "AAA111";
    protected const string PlacaB = "BBB222";

    protected static Alcance Ana => Cliente(Semilla.ClienteA, "ana");

    /// <summary>Una consulta de cada compañía, con su placa.</summary>
    protected async Task SembrarConsumosAsync(string nombreB = "Cliente Dos SAS")
    {
        await SembrarServicioAsync();
        await HabilitarAsync(Semilla.ClienteA, cupo: 500, nombre: "Cliente Uno SAS");
        await HabilitarAsync(Semilla.ClienteB, cupo: 500, nombre: nombreB);
        await ConsultarAsync(Semilla.ClienteA, PlacaA);
        await ConsultarAsync(Semilla.ClienteB, PlacaB);
    }

    protected async Task<Guid> GuardarConsultaAsync(Alcance quien, string nombre = "Mis placas", FiltrosConsulta? filtros = null, params string[] campos)
    {
        await using var db = NuevoContexto();
        var r = await new MisConsultasHandler(new ConsultasGuardadasRepositorio(db), Reloj).CrearAsync(quien, new SolicitudGuardarConsulta
        {
            Nombre = nombre, Filtros = filtros ?? new FiltrosConsulta { Periodo = "todo" },
            Campos = campos.Length == 0 ? ["placa", "compania"] : campos,
        }, CancellationToken.None);
        return r.Valor is { } v ? Guid.Parse(v.Id) : throw new InvalidOperationException("No se guardó la consulta de prueba.");
    }

    protected ArmadorCorreoConsulta Armador(IrucDb db) => new(new ConsumosRepositorio(db), Reloj);

    protected async Task<T> ProgramandoAsync<T>(Func<ProgramacionEnvioHandler, Task<T>> accion)
    {
        await using var db = NuevoContexto();
        return await accion(new ProgramacionEnvioHandler(
            new ConsultasGuardadasRepositorio(db), new ProgramacionesRepositorio(db), Armador(db), Reloj));
    }

    protected static SolicitudProgramacion Semanal(params string[] para) => new()
    {
        Periodicidad = "semanal", DiasSemana = [1], Hora = "08:00", Para = para.Length == 0 ? ["gerencia@cliente.test"] : para,
        Asunto = "Reporte {{consulta}}", Cuerpo = "Hola\n{{tabla}}",
    };

    protected Task<List<ProgramacionConsulta>> ProgramacionesAsync()
    {
        var db = NuevoContexto();
        return LeerAsync(db);

        static async Task<List<ProgramacionConsulta>> LeerAsync(IrucDb contexto)
        {
            await using (contexto)
                return await contexto.ProgramacionesConsulta.AsNoTracking().ToListAsync();
        }
    }
}
