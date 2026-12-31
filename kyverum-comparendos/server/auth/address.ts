/**
 * Dirección de quien hace la petición, en la forma que se usa para contar intentos:
 * la IPv4 tal cual, o el prefijo /64 en IPv6 (una misma conexión dispone de todo el /64).
 */
export function clientKey(req: { ip?: string; socket: { remoteAddress?: string } }): string {
  const address = req.ip || req.socket.remoteAddress || "unknown";
  const plain = address.replace(/^::ffff:(?=\d+\.\d+\.\d+\.\d+$)/i, "");
  if (!plain.includes(":")) return plain;
  const [head, tail = ""] = plain.split("::");
  const headParts = head ? head.split(":") : [];
  const tailParts = tail ? tail.split(":") : [];
  const missing = Math.max(0, 8 - headParts.length - tailParts.length);
  const full = plain.includes("::") ? [...headParts, ...Array<string>(missing).fill("0"), ...tailParts] : headParts;
  return `${full.slice(0, 4).map(part => part.toLowerCase().replace(/^0+(?=.)/, "")).join(":")}::/64`;
}
