// Pantalla de Configuración: campos que guardan recién al salir del campo o al apretar Enter,
// y el campo para elegir una carpeta.
import React, { useEffect, useState } from "react";
import { inputStyle } from "@/presentation/components/common/FormControls";

// Campo de texto que avisa el cambio recién al salir del campo o al tocar Enter.
// Para los datos que se guardan solos: antes salía un pedido de guardado por cada tecla.
export function CommitInput({
  value,
  onCommit,
  ...rest
}: { value: string; onCommit: (v: string) => void } & Omit<React.InputHTMLAttributes<HTMLInputElement>, "value" | "onChange">) {
  const [text, setText] = useState(value);
  useEffect(() => setText(value), [value]);
  const commit = () => {
    if (text !== value) onCommit(text);
  };
  return (
    <input
      {...rest}
      value={text}
      onChange={(e) => setText(e.currentTarget.value)}
      onBlur={commit}
      onKeyDown={(e) => {
        if (e.key === "Enter") commit();
      }}
    />
  );
}

export function FolderInput({
  value,
  placeholder,
  onChange,
  onBrowse,
}: {
  value: string;
  placeholder: string;
  onChange: (v: string) => void;
  onBrowse: () => void;
}) {
  return (
    <span style={{ display: "flex", gap: 6, flex: 1, alignItems: "center" }}>
      <CommitInput
        id="route-folder"
        value={value}
        placeholder={placeholder}
        onCommit={onChange}
        style={{ ...inputStyle, flex: 1, fontFamily: "ui-monospace, monospace" }}
      />
      <button
        type="button"
        onClick={onBrowse}
        style={{
          background: "var(--bg-elev-3)",
          border: "1px solid var(--border)",
          borderRadius: "var(--radius-sm)",
          padding: "6px 10px",
          color: "var(--fg)",
          fontSize: 11,
          cursor: "pointer",
        }}
      >
        Escribir ruta…
      </button>
    </span>
  );
}
