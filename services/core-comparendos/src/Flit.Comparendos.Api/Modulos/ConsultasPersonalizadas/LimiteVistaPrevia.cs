namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>
/// Tope sencillo de vistas previas por usuario: <see cref="Maximo"/> por <see cref="Ventana"/> (ventana deslizante, en memoria de
/// la réplica). La vista previa corre la consulta completa, así que sin tope sería un camino barato para cargar la base. No hay
/// política de limitación de tasa en el proyecto; si se agrega una global, esto se reemplaza por ella.
/// </summary>
public static class LimiteVistaPrevia
{
    public const int Maximo = 30;
    public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(1);

    private static readonly Dictionary<Guid, Queue<DateTimeOffset>> Usos = [];
    private static readonly Lock Candado = new();

    /// <summary>true si este uso cabe; false si el usuario ya llegó al tope en la última ventana.</summary>
    public static bool Permitir(Guid usuario, DateTimeOffset ahora)
    {
        lock (Candado)
        {
            if (!Usos.TryGetValue(usuario, out var cola))
                Usos[usuario] = cola = new Queue<DateTimeOffset>();
            while (cola.Count > 0 && ahora - cola.Peek() >= Ventana)
                cola.Dequeue();
            if (cola.Count >= Maximo)
                return false;
            cola.Enqueue(ahora);
            // Para que el diccionario no crezca con usuarios que ya no vuelven.
            if (Usos.Count > 5000)
                foreach (var k in Usos.Where(u => u.Value.Count == 0 || ahora - u.Value.Peek() >= Ventana).Select(u => u.Key).ToList())
                    Usos.Remove(k);
            return true;
        }
    }
}
