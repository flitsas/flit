/**
 * Crea el superusuario o, si el correo ya existe, lo deja como superusuario activo con la contraseña dada.
 * La contraseña se lee de la entrada estándar para que no quede en el historial ni en la lista de procesos.
 * Uso: printf '%s' "$CLAVE" | DATABASE_URL=... node dist/crear-superusuario.js correo@dominio "Nombre completo"
 */
import { hashPassword, passwordProblem } from "../server/auth/passwords";
import { audit, closeDb, getUserByEmail, insertUser, withUsersLock } from "../server/db";

async function readStdin(): Promise<string> {
  const chunks: Buffer[] = [];
  for await (const chunk of process.stdin) chunks.push(chunk as Buffer);
  return Buffer.concat(chunks).toString("utf8").replace(/\r?\n$/, "");
}

async function main() {
  const [emailArg, nameArg] = process.argv.slice(2);
  const email = (emailArg ?? "").trim().toLowerCase();
  const name = (nameArg ?? "").trim();
  if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email) || name.length < 2) throw new Error("Uso: crear-superusuario <correo> <nombre>");
  const password = await readStdin();
  const problem = passwordProblem(password);
  if (problem) throw new Error(problem);
  const passwordHash = await hashPassword(password);

  const outcome = await withUsersLock(async client => {
    const existing = await getUserByEmail(email, client);
    if (existing) {
      await client.query(
        `UPDATE users SET role = 'superadmin', active = true, name = $2, password_hash = $3, must_change_password = false,
           token_version = token_version + 1, updated_at = now() WHERE id = $1`,
        [existing.id, name, passwordHash],
      );
      await audit({ actorId: null, action: "user.superuser_set", targetId: existing.id, detail: { via: "consola" } }, client);
      return "actualizado";
    }
    const user = await insertUser({ email, name, role: "superadmin", passwordHash, mustChangePassword: false, createdBy: null }, client);
    await audit({ actorId: null, action: "user.superuser_created", targetId: user.id, detail: { via: "consola" } }, client);
    return "creado";
  });
  console.log(`superusuario ${outcome}: ${email}`);
}

main()
  .catch(error => {
    console.error((error as Error).message);
    process.exitCode = 1;
  })
  .finally(() => closeDb());
