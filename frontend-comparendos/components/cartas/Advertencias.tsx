import { InlineAlert } from "@flit/ui";

/** Lo que conviene saber antes de enviar y no lo impide. Con varias, cada una en su renglón. */
export function Advertencias({ textos }: { textos: string[] }) {
  if (textos.length === 0) return null;
  return (
    <InlineAlert tone="warning" compact vivo={false}>
      {textos.length === 1 ? (
        textos[0]
      ) : (
        <ul className="m-0 flex list-disc flex-col gap-0.5 pl-4">
          {textos.map((t) => (
            <li key={t}>{t}</li>
          ))}
        </ul>
      )}
    </InlineAlert>
  );
}
