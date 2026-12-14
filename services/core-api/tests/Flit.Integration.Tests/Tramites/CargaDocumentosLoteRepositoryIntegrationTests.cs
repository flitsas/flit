using Flit.Infrastructure.CargaDocumentos;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Integration.Tests.Postgres;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Integration.Tests.Tramites;

/// <summary>
/// HU #14997 (Feature #14995, épica #14676) — el repositorio y el lector de trámites del lote contra PostgreSQL real con
/// TODAS las migraciones (base efímera, nunca la local compartida ni un bucket): crear con su conjunto y auditoría en una
/// transacción, un lote activo por principal, idempotencia (incluida la carrera), tope de archivos y de bytes bajo lock,
/// aislamiento por compañía y dueño, y la búsqueda de candidatos por ID o placa.
/// </summary>
public sealed class CargaDocumentosLoteRepositoryIntegrationTests(PostgresDatabaseFixture fixture) : PostgresTestBase(fixture)
{
    private static readonly Guid CompanyA = new("b2010000-0000-7000-8000-000000014b01");
    private static readonly Guid CompanyB = new("b2020000-0000-7000-8000-000000014b02");
    private static readonly Guid UserA = new("0199c200-0000-7000-8000-000000014b01");
    private static readonly Guid UserB = new("0199c200-0000-7000-8000-000000014b02");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Mundo(ProcedureInstance TramiteA1, ProcedureInstance TramiteA2, ProcedureInstance TramiteB1, string TypeCode);

    private async Task<Mundo> SembrarAsync()
    {
        await using var ctx = NewContext();
        ctx.Tenants.Add(TenantSeed.New(CompanyA, "IT-CIA-14997A", false, null));
        ctx.Tenants.Add(TenantSeed.New(CompanyB, "IT-CIA-14997B", false, null));
        await ctx.SaveChangesAsync(Ct);
        foreach (var (id, mail) in new[] { (UserA, "carga-a@it.test"), (UserB, "carga-b@it.test") })
        {
            ctx.Users.Add(new Flit.Infrastructure.Persistence.Entities.Identity.User
            {
                Id = id, Email = mail, DisplayName = mail, Status = "active", HomeTenantId = CompanyA, CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await ctx.SaveChangesAsync(Ct);

        var tipo = await ctx.ProcedureTypes.AsNoTracking().OrderBy(t => t.Code).FirstAsync(Ct);
        ProcedureInstance Nuevo(Guid tenant, string? placa, string? vin) => new()
        {
            Id = Guid.NewGuid(), TenantId = tenant, ProcedureTypeId = tipo.Id, CreatedByUserId = UserA, CreatedAt = DateTimeOffset.UtcNow,
            Plate = placa, Vin = vin,
        };

        var a1 = Nuevo(CompanyA, "ABC123", "VIN-A1");
        var a2 = Nuevo(CompanyA, "DEF456", null);
        var b1 = Nuevo(CompanyB, "ABC123", "VIN-B1"); // MISMA placa que a1, otra compañía
        ctx.ProcedureInstances.AddRange(a1, a2, b1);
        await ctx.SaveChangesAsync(Ct);

        // El número de referencia lo asigna la base.
        await using var lectura = NewContext();
        var porId = await lectura.ProcedureInstances.AsNoTracking().Where(p => new[] { a1.Id, a2.Id, b1.Id }.Contains(p.Id)).ToDictionaryAsync(p => p.Id, Ct);
        return new Mundo(porId[a1.Id], porId[a2.Id], porId[b1.Id], tipo.Code);
    }

    private static NuevoLoteCarga NuevoLote(
        Guid tenant, Guid usuario, IEnumerable<ProcedureInstance> tramites, string? clave = null, string hash = "h1", string origen = "zip") =>
        new(
            Guid.CreateVersion7(), tenant, usuario, "Gestor", "tramites", "usuario", usuario, "manual", clave, clave is null ? null : hash,
            origen, true, [1, 2, 3],
            tramites.Select(t => new NuevoTramiteLote(t.Id, t.ReferenceNumber, t.Plate, "traspaso", t.Vin, null)).ToList(),
            DateTimeOffset.UtcNow);

    private static NuevoArchivoLote Archivo(Guid? destino, long bytes = 100) =>
        new(Guid.CreateVersion7(), destino, "doc.pdf", "FT1_X", "application/pdf", bytes, new string('a', 64), "storage/" + Guid.NewGuid().ToString("N"));

    [PostgresFact]
    public async Task Crear_guarda_lote_conjunto_y_auditoria_y_solo_el_dueno_lo_lee()
    {
        var m = await SembrarAsync();
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var nuevo = NuevoLote(CompanyA, UserA, [m.TramiteA1, m.TramiteA2]);

        var r = await repo.CrearAsync(nuevo, Ct);

        r.Estado.Should().Be(CrearLoteCargaEstado.Creado);
        await using var lectura = NewContext();
        var lecturaRepo = new CargaDocumentosLoteRepository(lectura);
        var lote = await lecturaRepo.ObtenerDelPrincipalAsync(nuevo.Id, CompanyA, UserA, Ct);
        lote.Should().NotBeNull();
        lote!.Status.Should().Be("subiendo");
        lote.TotalTramites.Should().Be(2);
        lote.OcrApplied.Should().BeTrue();
        lote.DekWrapped.Should().Equal(1, 2, 3);
        lote.LastActivityAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        (await lecturaRepo.ObtenerTramitesAsync(nuevo.Id, CompanyA, Ct)).Select(t => t.ProcedureInstanceId)
            .Should().BeEquivalentTo([m.TramiteA1.Id, m.TramiteA2.Id]);
        (await lectura.CargaDocumentosAudits.CountAsync(a => a.BatchId == nuevo.Id && a.Event == "lote_creado", Ct)).Should().Be(1);

        // Aislamiento: otro usuario o otra compañía no lo ven.
        (await lecturaRepo.ObtenerDelPrincipalAsync(nuevo.Id, CompanyA, UserB, Ct)).Should().BeNull();
        (await lecturaRepo.ObtenerDelPrincipalAsync(nuevo.Id, CompanyB, UserA, Ct)).Should().BeNull();
        (await lecturaRepo.ObtenerTramitesAsync(nuevo.Id, CompanyB, Ct)).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Un_segundo_lote_activo_del_mismo_principal_devuelve_el_activo_y_no_deja_nada()
    {
        var m = await SembrarAsync();
        var primero = NuevoLote(CompanyA, UserA, [m.TramiteA1]);
        await using (var ctx = NewContext())
            (await new CargaDocumentosLoteRepository(ctx).CrearAsync(primero, Ct)).Estado.Should().Be(CrearLoteCargaEstado.Creado);

        await using var ctx2 = NewContext();
        var segundo = await new CargaDocumentosLoteRepository(ctx2).CrearAsync(NuevoLote(CompanyA, UserA, [m.TramiteA2]), Ct);

        segundo.Estado.Should().Be(CrearLoteCargaEstado.LoteActivo);
        segundo.LoteActivoId.Should().Be(primero.Id);
        await using var lectura = NewContext();
        (await lectura.CargaDocumentosBatches.CountAsync(Ct)).Should().Be(1);
        (await lectura.CargaDocumentosBatchTramites.CountAsync(Ct)).Should().Be(1, "la transacción se deshizo completa");
    }

    [PostgresFact]
    public async Task Idempotencia_en_la_carrera_misma_clave_y_contenido_devuelve_el_lote_existente_y_otro_contenido_es_conflicto()
    {
        var m = await SembrarAsync();
        var primero = NuevoLote(CompanyA, UserA, [m.TramiteA1], clave: "envio-7", hash: "H");
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(primero, Ct);

        await using var ctx2 = NewContext();
        var repetido = await new CargaDocumentosLoteRepository(ctx2).CrearAsync(NuevoLote(CompanyA, UserA, [m.TramiteA1], clave: "envio-7", hash: "H"), Ct);
        await using var ctx3 = NewContext();
        var conflicto = await new CargaDocumentosLoteRepository(ctx3).CrearAsync(NuevoLote(CompanyA, UserA, [m.TramiteA1], clave: "envio-7", hash: "OTRO"), Ct);

        repetido.Estado.Should().Be(CrearLoteCargaEstado.Repetido);
        repetido.Lote!.Id.Should().Be(primero.Id);
        conflicto.Estado.Should().Be(CrearLoteCargaEstado.IdempotenciaConflicto);

        // La misma clave en OTRA compañía es otro lote (otro principal, otro tenant).
        await using var ctx4 = NewContext();
        var otraCompania = await new CargaDocumentosLoteRepository(ctx4).CrearAsync(NuevoLote(CompanyB, UserB, [m.TramiteB1], clave: "envio-7", hash: "H"), Ct);
        otraCompania.Estado.Should().Be(CrearLoteCargaEstado.Creado);
    }

    [PostgresFact]
    public async Task AgregarArchivos_incrementa_contadores_y_respeta_los_topes_bajo_lock()
    {
        var m = await SembrarAsync();
        var lote = NuevoLote(CompanyA, UserA, [m.TramiteA1, m.TramiteA2]);
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(lote, Ct);

        await using var ctx2 = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx2);
        var ahora = DateTimeOffset.UtcNow;

        var ok = await repo.AgregarArchivosAsync(lote.Id, CompanyA, UserA, [Archivo(m.TramiteA1.Id, 100), Archivo(null, 200)], 3, 1000, ahora, Ct);
        ok.Estado.Should().Be(AgregarArchivosEstado.Agregado);
        ok.TotalArchivos.Should().Be(2);

        (await repo.AgregarArchivosAsync(lote.Id, CompanyA, UserA, [Archivo(null), Archivo(null)], 3, 1000, ahora, Ct))
            .Estado.Should().Be(AgregarArchivosEstado.ExcedeTopeArchivos);
        (await repo.AgregarArchivosAsync(lote.Id, CompanyA, UserA, [Archivo(null, 801)], 3, 1000, ahora, Ct))
            .Estado.Should().Be(AgregarArchivosEstado.ExcedeTopeBytes);

        // Aislamiento: otro dueño u otra compañía no puede agregar.
        (await repo.AgregarArchivosAsync(lote.Id, CompanyA, UserB, [Archivo(null)], 3, 1000, ahora, Ct)).Estado.Should().Be(AgregarArchivosEstado.LoteNoEncontrado);
        (await repo.AgregarArchivosAsync(lote.Id, CompanyB, UserA, [Archivo(null)], 3, 1000, ahora, Ct)).Estado.Should().Be(AgregarArchivosEstado.LoteNoEncontrado);

        await using var lectura = NewContext();
        var guardado = await lectura.CargaDocumentosBatches.AsNoTracking().SingleAsync(Ct);
        guardado.FilesCount.Should().Be(2);
        guardado.LastActivityAt.Should().BeCloseTo(ahora, TimeSpan.FromSeconds(5));
        (await lectura.CargaDocumentosFiles.CountAsync(Ct)).Should().Be(2);
        (await lectura.CargaDocumentosFiles.AsNoTracking().OrderBy(f => f.SizeBytes).ToListAsync(Ct))
            .Select(f => (f.TargetInstanceId, f.AnalysisStatus, f.ConfirmStatus, f.OcrState))
            .Should().Equal((m.TramiteA1.Id, "pendiente", "pendiente", "sin_prompt"), ((Guid?)null, "pendiente", "pendiente", "sin_prompt"));
    }

    [PostgresFact]
    public async Task Un_lote_que_ya_no_esta_subiendo_no_admite_archivos()
    {
        var m = await SembrarAsync();
        var lote = NuevoLote(CompanyA, UserA, [m.TramiteA1]);
        await using (var ctx = NewContext())
            await new CargaDocumentosLoteRepository(ctx).CrearAsync(lote, Ct);
        await using (var ctx = NewContext())
            await ctx.CargaDocumentosBatches.Where(b => b.Id == lote.Id).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "en_cola"), Ct);

        await using var ctx2 = NewContext();
        (await new CargaDocumentosLoteRepository(ctx2).AgregarArchivosAsync(lote.Id, CompanyA, UserA, [Archivo(null)], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct))
            .Estado.Should().Be(AgregarArchivosEstado.LoteNoAdmiteArchivos);
    }

    [PostgresFact]
    public async Task Los_parametros_del_motor_vienen_de_la_fila_sembrada_por_el_DDL()
    {
        await SembrarAsync();
        await using var ctx = NewContext();
        var s = await new CargaDocumentosLoteRepository(ctx).ObtenerSettingsAsync(Ct);

        (s.MaxTramitesPerBatch, s.MaxFilesPerBatch, s.MaxTotalMb, s.RetentionHours, s.InactivityExpiryDays).Should().Be((100, 600, 600, 24, 7));
    }

    [PostgresFact]
    public async Task El_lector_busca_candidatos_por_ID_o_placa_acotado_a_la_compania_y_lee_tipo_y_vin()
    {
        var m = await SembrarAsync();
        await using var ctx = NewContext();
        var lector = new CargaDocumentosTramiteReader(ctx);

        // La placa ABC123 existe en A y en B: acotada a A solo aparece la de A.
        var enA = await lector.BuscarCandidatosAsync([], ["ABC123"], CompanyA, false, Ct);
        enA.Select(c => c.Id).Should().Equal(m.TramiteA1.Id);

        var porId = await lector.BuscarCandidatosAsync([m.TramiteA2.ReferenceNumber.ToUpperInvariant()], [], CompanyA, false, Ct);
        porId.Select(c => c.Id).Should().Equal(m.TramiteA2.Id);

        // El ID de un trámite de B, buscado acotado a A, no aparece (ni como pista).
        (await lector.BuscarCandidatosAsync([m.TramiteB1.ReferenceNumber.ToUpperInvariant()], [], CompanyA, false, Ct)).Should().BeEmpty();

        // Sin acotar (solo OT) trae las dos placas.
        (await lector.BuscarCandidatosAsync([], ["ABC123"], null, true, Ct)).Select(c => c.Id)
            .Should().BeEquivalentTo([m.TramiteA1.Id, m.TramiteB1.Id]);

        var datos = await lector.LeerDatosAsync(
            [new ProcedureInstanceRef(m.TramiteA1.Id, CompanyA, m.TramiteA1.ReferenceNumber, m.TramiteA1.Plate)], false, Ct);
        datos.Single().Should().Be(new TramiteDatosLote(m.TramiteA1.Id, m.TypeCode, "VIN-A1"));

        // Un par (id, tenant) que no corresponde no se lee.
        (await lector.LeerDatosAsync(
            [new ProcedureInstanceRef(m.TramiteA1.Id, CompanyB, m.TramiteA1.ReferenceNumber, m.TramiteA1.Plate)], false, Ct)).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Abrir_archivo_lee_solo_en_su_lote_y_compania_y_la_traza_archivo_abierto_la_admite_el_DDL()
    {
        var m = await SembrarAsync();
        await using var ctx = NewContext();
        var repo = new CargaDocumentosLoteRepository(ctx);
        var lote = NuevoLote(CompanyA, UserA, [m.TramiteA1]);
        (await repo.CrearAsync(lote, Ct)).Estado.Should().Be(CrearLoteCargaEstado.Creado);
        var archivo = Archivo(m.TramiteA1.Id);
        (await repo.AgregarArchivosAsync(lote.Id, CompanyA, UserA, [archivo], 600, long.MaxValue, DateTimeOffset.UtcNow, Ct))
            .Estado.Should().Be(AgregarArchivosEstado.Agregado);

        await using var lectura = NewContext();
        var lector = new CargaDocumentosLoteRepository(lectura);
        var leido = await lector.ObtenerParaAbrirAsync(lote.Id, CompanyA, archivo.Id, Ct);
        leido.Should().NotBeNull();
        leido!.StoragePath.Should().Be(archivo.StoragePath);
        leido.Mimetype.Should().Be("application/pdf");
        leido.OcrData.Should().BeNull("la ruta de abrir nunca trae el JSON del OCR");

        // Otra compañía, otro lote o un archivo que no existe: nada (indistinguibles).
        (await lector.ObtenerParaAbrirAsync(lote.Id, CompanyB, archivo.Id, Ct)).Should().BeNull();
        (await lector.ObtenerParaAbrirAsync(Guid.NewGuid(), CompanyA, archivo.Id, Ct)).Should().BeNull();
        (await lector.ObtenerParaAbrirAsync(lote.Id, CompanyA, Guid.NewGuid(), Ct)).Should().BeNull();

        // DDL 219: el CHECK de eventos admite 'archivo_abierto' y la traza guarda quién, compañía, lote, archivo y cuándo.
        await using var auditoria = NewContext();
        await new CargaDocumentosLoteRepository(auditoria).RegistrarAuditoriaAsync(
            CompanyA, lote.Id, CargaDocumentosAuditEvento.ArchivoAbierto, UserA, $"{{\"archivoId\":\"{archivo.Id:D}\"}}", Ct);

        await using var verificacion = NewContext();
        var fila = await verificacion.CargaDocumentosAudits.AsNoTracking()
            .SingleAsync(a => a.BatchId == lote.Id && a.Event == CargaDocumentosAuditEvento.ArchivoAbierto, Ct);
        (fila.TenantId, fila.ActorUserId).Should().Be((CompanyA, UserA));
        fila.Detail.Should().Contain(archivo.Id.ToString("D"));
        fila.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }
}
