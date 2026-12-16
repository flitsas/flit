// Épica #14492. /login vuelve a abrir la sesión si la cookie del hub sigue viva.
// /auth/logout la borra y la siguiente pantalla pide la contraseña.

export function cerrarSesionHub(): void {
  window.location.assign("/auth/logout");
}
