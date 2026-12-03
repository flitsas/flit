import type { CookieOptions } from "express";
import { SignJWT, jwtVerify } from "jose";

export const SESSION_COOKIE = "__Host-comparendos";
export const SESSION_HOURS = 12;

export type SessionClaims = { userId: number; tokenVersion: number };

function signingKey(): Uint8Array | null {
  const value = process.env.SESSION_SECRET ?? "";
  return value.length >= 32 ? new TextEncoder().encode(value) : null;
}

export function sessionsConfigured(): boolean {
  return signingKey() !== null;
}

export function sessionCookieOptions(): CookieOptions {
  return { httpOnly: true, secure: true, sameSite: "lax", path: "/", maxAge: SESSION_HOURS * 60 * 60 * 1000 };
}

export async function signSession(claims: SessionClaims): Promise<string> {
  const key = signingKey();
  if (!key) throw new Error("SESSION_SECRET is not configured");
  return new SignJWT({ tv: claims.tokenVersion })
    .setProtectedHeader({ alg: "HS256" })
    .setSubject(String(claims.userId))
    .setIssuedAt()
    .setExpirationTime(`${SESSION_HOURS}h`)
    .sign(key);
}

export async function verifySession(token: string | undefined): Promise<SessionClaims | null> {
  const key = signingKey();
  if (!key || !token) return null;
  try {
    const { payload } = await jwtVerify(token, key, { algorithms: ["HS256"] });
    const userId = Number(payload.sub);
    const tokenVersion = Number(payload.tv);
    return Number.isInteger(userId) && userId > 0 && Number.isInteger(tokenVersion) ? { userId, tokenVersion } : null;
  } catch {
    return null;
  }
}
