import { useEffect, useLayoutEffect, useRef, useState, type InputHTMLAttributes } from "react";
import { createPortal } from "react-dom";
import { useQuery } from "@tanstack/react-query";
import { api } from "./api";

type Props = Omit<InputHTMLAttributes<HTMLInputElement>, "onChange" | "value"> & {
  /** Which box this is, as the server knows it, for example "expense.paidTo". */
  field: string;
  value: string;
  onChange: (v: string) => void;
  /** Enter with the list closed, for moving on to the next box. */
  onEnter?: () => void;
};

/**
 * A text box that offers what was typed before in the same box, after the first two letters, so names and descriptions
 * are spelled the same way each time. Arrow keys and Enter pick one; the list floats over the page so a table never cuts it off.
 */
export function SuggestInput({ field, value, onChange, onEnter, className, onKeyDown, onBlur, ...rest }: Props) {
  const [term, setTerm] = useState("");
  const [open, setOpen] = useState(false);
  const [hi, setHi] = useState(0);
  const [pos, setPos] = useState<{ left: number; width: number; top?: number; bottom?: number; maxHeight: number } | null>(null);
  const box = useRef<HTMLInputElement>(null);
  useEffect(() => { const t = setTimeout(() => setTerm(value.trim()), 180); return () => clearTimeout(t); }, [value]);
  const sug = useQuery({
    queryKey: ["suggest", field, term],
    queryFn: () => api.get<{ value: string; used: number }[]>(`/api/suggest?field=${encodeURIComponent(field)}&q=${encodeURIComponent(term)}`),
    enabled: open && term.length >= 2, staleTime: 60_000, retry: false,
  });
  const list = (sug.data ?? []).filter((x) => x.value.toUpperCase() !== value.trim().toUpperCase());
  const show = open && term.length >= 2 && list.length > 0;
  const choose = (v: string) => { onChange(v); setOpen(false); };

  useLayoutEffect(() => {
    if (!show) { setPos(null); return; }
    const place = () => {
      const r = box.current?.getBoundingClientRect();
      if (!r) return;
      const gap = 4, edge = 12;
      const below = window.innerHeight - r.bottom - gap - edge, above = r.top - gap - edge;
      const want = Math.min(list.length * 36 + 10, 320);
      const width = Math.min(Math.max(r.width, 260), window.innerWidth - 2 * edge);
      const left = Math.max(edge, Math.min(r.left, window.innerWidth - width - edge));
      if (below >= want || below >= above) setPos({ left, width, top: r.bottom + gap, maxHeight: Math.max(110, below) });
      else setPos({ left, width, bottom: window.innerHeight - r.top + gap, maxHeight: Math.max(110, above) });
    };
    place();
    window.addEventListener("resize", place);
    window.addEventListener("scroll", place, true);
    return () => { window.removeEventListener("resize", place); window.removeEventListener("scroll", place, true); };
  }, [show, list.length]);

  return (
    <>
      <input {...rest} ref={box} className={className} value={value} autoComplete="off" role="combobox" aria-expanded={show} aria-autocomplete="list"
        onChange={(e) => { onChange(e.target.value); setOpen(true); setHi(0); }}
        onBlur={(e) => { setTimeout(() => setOpen(false), 120); onBlur?.(e); }}
        onKeyDown={(e) => {
          if (show) {
            if (e.key === "ArrowDown") { e.preventDefault(); setHi((hi + 1) % list.length); return; }
            if (e.key === "ArrowUp") { e.preventDefault(); setHi((hi - 1 + list.length) % list.length); return; }
            if (e.key === "Enter") { e.preventDefault(); choose(list[Math.min(hi, list.length - 1)].value); return; }
            if (e.key === "Escape") { setOpen(false); return; }
          } else if (e.key === "Enter" && onEnter) { e.preventDefault(); onEnter(); return; }
          onKeyDown?.(e);
        }} />
      {show && pos ? createPortal(
        <div className="suglist" role="listbox" style={{ left: pos.left, width: pos.width, top: pos.top, bottom: pos.bottom, maxHeight: pos.maxHeight }}>
          {list.map((x, i) => (
            <button type="button" key={x.value} role="option" aria-selected={i === hi} className={i === hi ? "on" : ""}
              onMouseDown={(e) => e.preventDefault()} onMouseEnter={() => setHi(i)} onClick={() => choose(x.value)}>
              <span>{x.value}</span><em>{x.used > 1 ? `used ${x.used} times` : ""}</em>
            </button>
          ))}
        </div>, document.body) : null}
    </>
  );
}
