using Flit.Comparendos.Domain.Tiempo;
using static Flit.Comparendos.Api.Modulos.SeguimientoDiario.TextoSeguimiento;

namespace Flit.Comparendos.Api.Modulos.SeguimientoDiario;

/// <summary>
/// El mensaje del día. Función pura: los mismos datos dan siempre el mismo texto, y son los de la pantalla. Lo usan el botón «Copiar
/// mensaje» y el correo. No afirma nunca que un comparendo se pagó: solo que ya no aparece en las fuentes.
/// </summary>
public static class MensajeSeguimiento
{
    /// <summary>Cuántos se nombran por lista antes de «y N más». La tabla de la pestaña los trae todos.</summary>
    public const int MaxNombrados = 5;

    public static string Armar(DatosSeguimiento d, DateTimeOffset ahora)
    {
        ArgumentNullException.ThrowIfNull(d);
        var hoy = ColombiaTime.DayOf(ahora);
        var lineas = new List<string> { $"Consultas: {Consultas(d, hoy)}", $"Comparendos activos: {Activos(d)}", Entraron(d), Salieron(d) };
        if (d.EnRevision > 0)
        {
            lineas.Add(d.EnRevision == 1
                ? "En revisión: 1 comparendo que dejó de aparecer. Sigue activo hasta que se confirme."
                : $"En revisión: {d.EnRevision} comparendos que dejaron de aparecer al mismo tiempo. Siguen activos hasta que se confirme.");
        }

        lineas.Add($"Descuentos por vencer: {Descuentos(d, hoy)}");
        return $"{UnRenglon(Encabezado(d, ahora, hoy))}\n\n{string.Join('\n', lineas.Select(l => $"- {UnRenglon(l)}"))}";
    }

    /// <summary>Los nombres vienen de las fuentes o los escribe un usuario: un salto de línea en uno de ellos no puede partir ni agregar renglones.</summary>
    private static string UnRenglon(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>El mismo mensaje para un correo: el saludo y la lista.</summary>
    public static string Html(string mensaje)
    {
        ArgumentNullException.ThrowIfNull(mensaje);
        var lineas = mensaje.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
        return $"<p>{E(lineas[0])}</p><ul style=\"margin:0 0 16px;padding-left:20px;line-height:1.6\">{string.Concat(lineas.Skip(1).Select(l => $"<li style=\"margin-bottom:6px\">{E(l.StartsWith("- ", StringComparison.Ordinal) ? l[2..] : l)}</li>"))}</ul>";
    }

    private static string Encabezado(DatosSeguimiento d, DateTimeOffset ahora, DateOnly hoy)
    {
        var hora = ColombiaTime.From(ahora).Hour;
        var saludo = hora < 12 ? "Buenos días" : hora < 19 ? "Buenas tardes" : "Buenas noches";
        var (dia, desde) = (d.Periodo.Dia, d.Periodo.Desde);
        // Solo se aclara cuando no cubre lo de siempre (desde las 8:00 a. m. de ayer).
        var aclaracion = !d.Periodo.HastaAhora ? $" (desde {ElDia(ColombiaTime.DayOf(desde), dia)} {ALas(desde)} hasta el cierre del día)"
            : d.Periodo.EsDeUnDia ? string.Empty
            : $" (desde {Cuando(desde, dia)})";
        return $"{saludo}. Seguimiento de Comparendos, {d.Empresa.Nombre}, {Dia(dia, hoy)}{aclaracion}:";
    }

    private static string Consultas(DatosSeguimiento d, DateOnly hoy)
    {
        var c = d.Consultas;
        var frases = new List<string>();
        if (c.Corrieron > 0)
        {
            if (LasQueRespondieron(d) is { } bien)
                frases.Add(bien);
            frases.AddRange(Fallas(c.Fallas.Where(f => f.Vigente), hoy, vigentes: true));
            frases.AddRange(Fallas(c.Fallas.Where(f => !f.Vigente), hoy, vigentes: false));
            if (frases.Count == 0)
                frases.Add(c is { ConSimit: false, Municipios: 0 } ? "no había NIT ni placas para consultar." : "respondieron bien.");
        }

        if (c.NoCorrieron > 0)
            frases.Add(NoCorrieron(d, hoy));
        if (c.EnCurso > 0)
            frases.Add(EnCurso(d, hoy));
        if (c.Proxima is { } proxima && !c.CorrioHoy && c.NoCorrieron == 0 && c.EnCurso == 0)
            frases.Add(c.Corrieron > 0 ? Punto($"las de hoy todavía no corren; la próxima es {ALas(proxima)}") : Punto($"todavía no ha corrido ninguna; la próxima es hoy {ALas(proxima)}"));
        if (frases.Count == 0)
            frases.Add(c.HayProgramadas ? "no hubo ninguna en este periodo." : "la empresa no tiene consultas programadas.");
        // La primera sigue a «Consultas:» y va en minúscula (salvo el nombre de un municipio); las demás empiezan una frase.
        return string.Join(' ', frases.Select((f, i) => i == 0 ? f : Mayuscula(f)));
    }

    /// <summary>«el SIMIT y 7 de 8 municipios respondieron bien.»; null si no respondió bien ninguna.</summary>
    private static string? LasQueRespondieron(DatosSeguimiento d)
    {
        var c = d.Consultas;
        var vigentes = c.Fallas.Where(f => f.Vigente).ToList();
        var simit = c.ConSimit && !vigentes.Any(f => f.EsSimit);
        // Si falló la consulta de municipios completa, no se sabe de ninguno.
        var municipios = vigentes.Any(f => !f.EsMunicipio && !f.EsSimit) ? 0 : c.Municipios - vigentes.Where(f => f.EsMunicipio).Select(f => f.Fuente).Distinct().Count();
        var bien = new List<string>();
        if (simit)
            bien.Add("el SIMIT");
        if (municipios > 0)
            bien.Add(municipios < c.Municipios ? $"{municipios} de {c.Municipios} municipios" : municipios == 1 ? "el municipio" : $"los {municipios} municipios");
        if (bien.Count == 0)
            return null;
        var enTodas = c.Fallas.Count == 0 && c.NoCorrieron == 0 && !d.Periodo.EsDeUnDia && c.Corrieron > 1 ? $" en las {c.Corrieron} consultas" : string.Empty;
        return $"{Unir(bien)} {(bien.Count > 1 || municipios > 1 ? "respondieron" : "respondió")} bien{enTodas}.";
    }

    /// <summary>Los municipios que fallan por lo mismo y desde el mismo momento se dicen juntos.</summary>
    private static IEnumerable<string> Fallas(IEnumerable<FallaSeguimiento> fallas, DateOnly hoy, bool vigentes)
    {
        foreach (var g in fallas.GroupBy(f => (f.Desde, f.Motivo, Grupo: f.EsMunicipio ? "municipio" : f.Fuente)))
        {
            var nombres = g.Select(f => f.Fuente).Distinct().ToList();
            var varios = nombres.Count > 1;
            yield return vigentes
                ? $"{Unir(Recortar(nombres))} {(varios ? "fallan" : "falla")} desde {Cuando(g.Key.Desde, hoy)}: {g.Key.Motivo}."
                : $"{Unir(Recortar(nombres))} {(varios ? "fallaron" : "falló")} {Cuando(g.Key.Desde, hoy)} y ya se {(varios ? "recuperaron" : "recuperó")}.";
        }
    }

    private static string Fuente(RondaSeguimiento r) => r.Fuente.Replace("Municipios", "municipios", StringComparison.Ordinal);

    /// <summary>«la de municipios por NIT de hoy a las 7:50 a. m. sigue corriendo.»: el resultado sale en el seguimiento siguiente.</summary>
    private static string EnCurso(DatosSeguimiento d, DateOnly hoy)
    {
        var filas = d.Rondas.Where(r => r.Estado == EstadoRonda.EnCurso).OrderBy(r => r.Cuando).ToList();
        var verbo = d.Periodo.HastaAhora ? "sigue" : "seguía";
        return $"{Unir(Recortar(filas.Select(f => $"la de {Fuente(f)} {DeCuando(f.Cuando, hoy)}").ToList()))} {(filas.Count > 1 ? $"{verbo}n" : verbo)} corriendo{(d.Periodo.HastaAhora ? string.Empty : " al cierre")}.";
    }

    private static string NoCorrieron(DatosSeguimiento d, DateOnly hoy)
    {
        var filas = d.Rondas.Where(r => r.Estado == EstadoRonda.NoCorrio).OrderBy(r => r.Cuando).ToList();
        return filas.Count == 1
            ? Punto($"no corrió la de {Fuente(filas[0])} {DeCuando(filas[0].Cuando, hoy)}")
            : $"no corrieron {filas.Count} programadas: {Unir(Recortar(filas.Select(f => $"{Fuente(f)} ({Cuando(f.Cuando, hoy)})").ToList()))}.";
    }

    private static string Activos(DatosSeguimiento d)
    {
        var corte = d.Periodo.DesdeElCorte ? "en el corte anterior" : "al inicio del periodo";
        var diferencia = d.Activos - d.ActivosAlInicio;
        return diferencia == 0
            ? $"{Miles(d.Activos)}, igual que {corte}."
            : $"{Miles(d.Activos)}, {EnLetras(Math.Abs(diferencia))} {(diferencia > 0 ? "más" : "menos")} que {corte} ({Miles(d.ActivosAlInicio)}).";
    }

    private static string Entraron(DatosSeguimiento d) => d.Entraron.Count switch
    {
        0 => "Entraron: ninguno.",
        1 => $"Entró 1: {Nombrar(d.Entraron)}.",
        var n => $"Entraron {Miles(n)}: {Nombrar(d.Entraron)}.",
    };

    private static string Salieron(DatosSeguimiento d)
    {
        if (d.Salieron.Count == 0)
            return "Salieron: ninguno.";
        var cabeza = d.Salieron.Count == 1 ? "Salió 1" : $"Salieron {Miles(d.Salieron.Count)}";
        var deLaFuente = d.Salieron.Where(m => !m.PorUsuario).ToList();
        var porUsuario = d.Salieron.Where(m => m.PorUsuario).ToList();
        var fuente = deLaFuente.Count == 1 ? "ya no aparece en las fuentes" : "ya no aparecen en las fuentes";
        var usuario = porUsuario.Count == 1 ? "lo inactivó un usuario" : "los inactivó un usuario";
        return porUsuario.Count == 0 ? $"{cabeza}, {fuente}: {Nombrar(deLaFuente)}."
            : deLaFuente.Count == 0 ? $"{cabeza}, {usuario}: {Nombrar(porUsuario)}."
            : $"{cabeza}. {Miles(deLaFuente.Count)} {fuente}: {Nombrar(deLaFuente)}. {Miles(porUsuario.Count)} {usuario}: {Nombrar(porUsuario)}.";
    }

    private static string Nombrar(IReadOnlyList<MovimientoSeguimiento> lista) =>
        Unir(Recortar(lista.OrderBy(m => m.Cuando).ThenBy(m => m.Placa, StringComparer.Ordinal)
            .Select(m => $"{Quien(m.Placa, m.Numero)}{Detalle(m.Organismo, Pesos(m.Valor))}").ToList()));

    private static string Quien(string? placa, string numero) => string.IsNullOrWhiteSpace(placa) ? $"el comparendo {numero}" : placa;

    private static string Detalle(params string?[] partes)
    {
        var con = partes.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return con.Count == 0 ? string.Empty : $" ({string.Join(", ", con)})";
    }

    /// <summary>Los primeros <see cref="MaxNombrados"/> y «N más».</summary>
    private static List<string> Recortar(List<string> todos) =>
        todos.Count <= MaxNombrados ? todos : [.. todos.Take(MaxNombrados), $"{Miles(todos.Count - MaxNombrados)} más"];

    private static string Descuentos(DatosSeguimiento d, DateOnly hoy)
    {
        if (d.Descuentos.Count == 0)
            return d.Periodo.HastaAhora ? "ninguno vence hoy ni en los próximos dos días hábiles." : "ninguno en ese día ni en los dos días hábiles siguientes.";

        // Una placa con varios comparendos se nombra una vez, con cuántos son y en qué organismos.
        var placas = d.Descuentos.GroupBy(x => (x.Vence, x.Porcentaje, Quien: Quien(x.Placa, x.Numero)))
            .OrderBy(g => g.Key.Vence).ThenByDescending(g => g.Key.Porcentaje).ThenByDescending(g => g.Count()).ThenBy(g => g.Key.Quien, StringComparer.Ordinal).ToList();
        var frases = new List<string>();
        int? dicho = null;
        foreach (var fecha in placas.Take(MaxNombrados).GroupBy(g => g.Key.Vence))
        {
            var partes = new List<string>();
            foreach (var g in fecha)
            {
                var organismos = Unir(g.Select(x => x.Organismo).Where(o => o.Length > 0).Distinct().ToList());
                partes.Add($"{(dicho == g.Key.Porcentaje ? "el de" : $"el {g.Key.Porcentaje} % de")} {g.Key.Quien}{Detalle(g.Count() > 1 ? $"{g.Count()} comparendos" : null, organismos)}");
                dicho = g.Key.Porcentaje;
            }

            var verbo = (fecha.Key < hoy, partes.Count > 1) switch { (true, true) => "vencían", (true, false) => "vencía", (false, true) => "vencen", _ => "vence" };
            var cuando = fecha.Key == hoy ? "hoy" : fecha.Key == hoy.AddDays(1) ? "mañana" : $"el {Dia(fecha.Key, hoy)}";
            frases.Add(frases.Count == 0 ? $"{Unir(partes)} {verbo} {cuando}." : $"{Mayuscula(cuando)} {verbo} {Unir(partes)}.");
        }

        var sinNombrar = placas.Skip(MaxNombrados).Sum(g => g.Count());
        if (sinNombrar > 0)
            frases.Add(sinNombrar == 1 ? "Hay 1 comparendo más con descuento por vencer." : $"Hay {sinNombrar} comparendos más con descuento por vencer.");
        return string.Join(' ', frases);
    }
}
