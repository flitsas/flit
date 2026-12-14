namespace Flit.Iruc.Api.Seguridad;

/// <summary>
/// Credencial de un proveedor en memoria (HU #14864). Su <see cref="ToString"/> nunca muestra el valor, así que
/// interpolarla en un mensaje o en un log no la filtra; el valor solo sale por <see cref="Revelar"/>, al momento de usarla.
/// </summary>
public sealed class CredencialSecreta
{
    private readonly string _valor;

    public CredencialSecreta(string valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            throw new ArgumentException("La credencial no puede estar vacía.", nameof(valor));
        _valor = valor;
    }

    public string Revelar() => _valor;

    public override string ToString() => "***";
}
