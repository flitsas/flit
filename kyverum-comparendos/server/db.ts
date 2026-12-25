import pg from "pg";
import type { Role } from "@shared/roles";

let pool: pg.Pool | null = null;

export function db(): pg.Pool {
  if (!pool) {
    const connectionString = process.env.DATABASE_URL;
    if (!connectionString) throw new Error("DATABASE_URL is not configured");
    // Nunca se espera una conexión para siempre: si el grupo se agota, la operación falla a los diez segundos.
    pool = new pg.Pool({ connectionString, max: 20, connectionTimeoutMillis: 10_000 });
    // Un corte de la base no debe tumbar el proceso: la siguiente consulta abre otra conexión.
    pool.on("error", error => console.warn("[db] conexión perdida:", (error as { code?: string }).code ?? error.name));
  }
  return pool;
}

export async function closeDb(): Promise<void> {
  const current = pool;
  pool = null;
  await current?.end();
}

export async function pingDb(): Promise<boolean> {
  try {
    await db().query("SELECT 1");
    return true;
  } catch {
    return false;
  }
}

type Queryable = Pick<pg.Pool, "query">;

export type User = {
  id: number;
  email: string;
  name: string;
  role: Role;
  passwordHash: string;
  mustChangePassword: boolean;
  active: boolean;
  tokenVersion: number;
  createdBy: number | null;
  empresaId: number | null;
  createdAt: Date;
  lastLoginAt: Date | null;
};

const COLUMNS = `id, email, name, role, password_hash AS "passwordHash", must_change_password AS "mustChangePassword",
  active, token_version AS "tokenVersion", created_by AS "createdBy", empresa_id AS "empresaId", created_at AS "createdAt", last_login_at AS "lastLoginAt"`;

export class EmailTakenError extends Error {}

/** Las operaciones que cambian cuentas van de una en una: así dos personas no se pisan sobre la misma cuenta. */
export async function withUsersLock<T>(work: (client: pg.PoolClient) => Promise<T>): Promise<T> {
  const client = await db().connect();
  try {
    await client.query("BEGIN");
    await client.query("SELECT pg_advisory_xact_lock(7301001)");
    const result = await work(client);
    await client.query("COMMIT");
    return result;
  } catch (error) {
    await client.query("ROLLBACK").catch(() => undefined);
    throw error;
  } finally {
    client.release();
  }
}

export async function getUserById(id: number, on: Queryable = db()): Promise<User | null> {
  const { rows } = await on.query<User>(`SELECT ${COLUMNS} FROM users WHERE id = $1`, [id]);
  return rows[0] ?? null;
}

export async function getUserByEmail(email: string, on: Queryable = db()): Promise<User | null> {
  const { rows } = await on.query<User>(`SELECT ${COLUMNS} FROM users WHERE email = $1`, [email.toLowerCase()]);
  return rows[0] ?? null;
}

/** Sin empresa (plataforma) se listan todas las cuentas; con empresa, solo las suyas. */
export async function listUsers(empresaId: number | null = null): Promise<User[]> {
  const { rows } = await db().query<User>(
    `SELECT ${COLUMNS} FROM users WHERE ($1::int IS NULL OR empresa_id = $1) ORDER BY active DESC, lower(name), id`,
    [empresaId],
  );
  return rows;
}

export async function insertUser(
  input: { email: string; name: string; role: Role; passwordHash: string; mustChangePassword: boolean; createdBy: number | null; empresaId?: number | null },
  on: Queryable = db(),
): Promise<User> {
  try {
    const { rows } = await on.query<User>(
      `INSERT INTO users (email, name, role, password_hash, must_change_password, created_by, empresa_id)
       VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING ${COLUMNS}`,
      [input.email.toLowerCase(), input.name, input.role, input.passwordHash, input.mustChangePassword, input.createdBy, input.empresaId ?? null],
    );
    return rows[0];
  } catch (error) {
    if ((error as { code?: string }).code === "23505") throw new EmailTakenError();
    throw error;
  }
}

export async function updateUserFields(
  id: number,
  patch: { name?: string; role?: Role; active?: boolean },
  endSessions: boolean,
  on: Queryable = db(),
): Promise<User> {
  const { rows } = await on.query<User>(
    `UPDATE users SET name = COALESCE($2, name), role = COALESCE($3, role), active = COALESCE($4, active),
       token_version = token_version + $5, updated_at = now()
     WHERE id = $1 RETURNING ${COLUMNS}`,
    [id, patch.name ?? null, patch.role ?? null, patch.active ?? null, endSessions ? 1 : 0],
  );
  return rows[0];
}

/** Cambiar la contraseña cierra todas las sesiones abiertas de esa cuenta. */
export async function setPassword(id: number, passwordHash: string, mustChangePassword: boolean, on: Queryable = db()): Promise<User> {
  const { rows } = await on.query<User>(
    `UPDATE users SET password_hash = $2, must_change_password = $3, token_version = token_version + 1, updated_at = now()
     WHERE id = $1 RETURNING ${COLUMNS}`,
    [id, passwordHash, mustChangePassword],
  );
  return rows[0];
}

export async function endSessions(id: number): Promise<void> {
  await db().query("UPDATE users SET token_version = token_version + 1 WHERE id = $1", [id]);
}

export async function recordLogin(id: number): Promise<void> {
  await db().query("UPDATE users SET last_login_at = now() WHERE id = $1", [id]);
}

export async function audit(
  entry: { actorId: number | null; action: string; targetId?: number | null; detail?: Record<string, unknown>; address?: string },
  on: Queryable = db(),
): Promise<void> {
  await on.query("INSERT INTO audit_log (actor_id, action, target_id, detail, address) VALUES ($1, $2, $3, $4, $5)", [
    entry.actorId,
    entry.action,
    entry.targetId ?? null,
    JSON.stringify(entry.detail ?? {}),
    entry.address ?? null,
  ]);
}
