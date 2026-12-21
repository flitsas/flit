// Tipos de los imports de imagen para la comprobación del paquete. Dentro de una app de Next manda la
// declaración de `next/image-types/global` (StaticImageData), que también encaja con `url()`.
declare module "*.webp" {
  const asset: string | { src: string; width?: number; height?: number };
  export default asset;
}
