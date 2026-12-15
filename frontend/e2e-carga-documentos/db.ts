import { execFileSync } from 'node:child_process';
import { PG } from './entorno';

/** Ejecuta SQL con psql (por stdin: nada se interpola en una línea de comandos) y devuelve las filas separadas por tabulador. */
export function sql(consulta: string): string[][] {
  const salida = execFileSync(
    PG.psql,
    ['-h', PG.host, '-p', PG.port, '-U', PG.user, '-d', PG.db, '-v', 'ON_ERROR_STOP=1', '-X', '-q', '-t', '-A', '-F', '\t'],
    { input: consulta, env: { ...process.env, PGPASSWORD: PG.password }, encoding: 'utf8' },
  );
  return salida
    .split(/\r?\n/)
    .filter((l) => l.length > 0)
    .map((l) => l.split('\t'));
}

/** Comillas de literal SQL. */
export const lit = (v: string) => `'${v.replace(/'/g, "''")}'`;
