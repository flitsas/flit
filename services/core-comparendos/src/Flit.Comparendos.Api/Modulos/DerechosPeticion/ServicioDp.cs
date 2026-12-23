using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Plazos;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

public sealed record Bloqueo(string Codigo, string Mensaje);

/// <summary>Lo que muestra la vista previa: bloqueos, advertencias que no bloquean, destinatarios, firmante y anexos.</summary>
public sealed record PreparacionDp(
    TipologiaDp Tipologia,
    IReadOnlyList<Bloqueo> Bloqueos,
    IReadOnlyList<string> Advertencias,
    OrganismoTransito? Organismo,
    RepresentanteLegal? Representante,
    IReadOnlyList<(string Nombre, Guid ArchivoId)> Anexos,
    ConfiguracionEmpresa Config,
    EstadoLegal EstadoLegal);

/// <summary>
/// Derechos de petición (HU #13488; ADO #12980; §6.7-6.9). Sin agente de IA [Excel C16]: se sugieren las tipologías
/// habilitadas que proceden en el estado legal actual (RN-147). Un DP por comparendo [Excel J4]; no sobre pagados
/// [Excel J13] ni inactivos. FLIT nunca es peticionario: firma el representante legal configurado [Excel P6, J7]. El
/// radicado se asigna al enviar (RN-140), consecutivo por prefijo y año (RN-141).
/// </summary>
public sealed partial class ServicioDp(
    ComparendosDb db,
    Capacidades capacidades,
    ResolutorRepresentante resolutor,
    ServicioPlantillas plantillas,
    ContextoPlantilla contexto,
    ServicioCorreo correo,
    RegistroArchivos archivos,
    CalendarioService calendario,
    Timeline timeline,
    Reloj reloj,
    IUsuariosEmpresa usuarios,
    Auditoria auditoria,
    Cartas.EstadosCarta estadosCarta,
    Marca.IMarcaEmpresa marca)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
