namespace Flit.Admin.Domain.Plataforma.Soat;

/// <summary>El código ya existe, también en un tramo inactivo. El API responde 409.</summary>
public sealed class SoatBandDuplicateException() : Exception("Ya existe un tramo con ese código.");

/// <summary>El rango se cruza con otro tramo activo (PostgreSQL 23P01). El API responde 422.</summary>
public sealed class SoatBandOverlapException() : Exception("El rango se cruza con otro tramo activo.");

/// <summary>Los límites no cambian si el tramo tiene primas en algún año. El API responde 422.</summary>
public sealed class SoatBandHasTariffsException() : Exception("El tramo tiene tarifas.");

public sealed class SoatBandNotFoundException() : Exception("El tramo no existe.");

/// <summary>Otra persona cambió el tramo. El API responde 409.</summary>
public sealed class SoatBandConcurrencyException() : Exception("El tramo fue modificado por otra operación.");
