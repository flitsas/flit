-- Respuesta de la autoridad a cada derecho de petición enviado: cuándo contestó y en qué sentido.
-- Con la fecha de envío se calcula el vencimiento del término; con la de respuesta, si contestó a tiempo.
ALTER TABLE peticiones
  ADD COLUMN respuesta_at date,
  ADD COLUMN respuesta_sentido text CHECK (respuesta_sentido IN ('favorable', 'parcial', 'desfavorable', 'sin_fondo')),
  ADD COLUMN respuesta_nota text NOT NULL DEFAULT '',
  ADD COLUMN respondido_por integer REFERENCES users (id);
