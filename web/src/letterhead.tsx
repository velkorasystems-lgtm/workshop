import { useState } from "react";

/**
 * The garage's letterhead, when one has been uploaded in Settings: its top across the page, and its bottom repeated at the
 * foot of every printed page. Reports "none" when there is no letterhead, so the caller can fall back to the plain heading.
 */
export function useLetterhead() {
  const [top, setTop] = useState<"wait" | "yes" | "no">("wait");
  const [bottom, setBottom] = useState(true);
  const Top = top === "no" ? null : <div className="lh-top" style={top === "wait" ? { display: "none" } : undefined}>
    <img src="/api/garage/logo?slot=2" alt="" onLoad={() => setTop("yes")} onError={() => setTop("no")} /></div>;
  const Bottom = top === "yes" && bottom ? <><div className="lh-bottom-gap" /><div className="lh-bottom"><img src="/api/garage/logo?slot=3" alt="" onError={() => setBottom(false)} /></div></> : null;
  return { has: top === "yes", none: top === "no", Top, Bottom };
}

