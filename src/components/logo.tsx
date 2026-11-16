import Image from "next/image";

/** Brand artwork lives in /public/brand (transparent PNGs: blue for light theme, white for dark). Both are rendered; CSS shows the one that matches html[data-theme]. */
function Art({ light, dark, ratio, height, alt }: { light: string; dark: string; ratio: number; height: number; alt: string }) {
  const w = Math.round(height * ratio);
  const style = { height, width: "auto" } as const;
  return (
    <>
      <Image className="logo-img logo-img-light" src={light} alt={alt} width={w} height={height} style={style} unoptimized priority />
      <Image className="logo-img logo-img-dark" src={dark} alt="" aria-hidden width={w} height={height} style={style} unoptimized priority />
    </>
  );
}

/** The shield alone (collapsed sidebar). */
export function LogoMark({ size = 34 }: { size?: number }) {
  return <Art light="/brand/mark-light.png" dark="/brand/mark-dark.png" ratio={548 / 664} height={size} alt="Annaba Asset" />;
}

/** Shield + "ANNABA DIGITAL INDONESIA". `size` is the height of the shield, so existing callers keep their scale. */
export function Logo({ size = 34 }: { size?: number }) {
  return (
    <div className="logo">
      <Art light="/brand/logo-light.png" dark="/brand/logo-dark.png" ratio={2396 / 532} height={Math.round(size * 1.15)} alt="Annaba Asset" />
    </div>
  );
}

/** A QR-like block (decorative): three finder squares and a fixed scatter of modules. */
function QrBlock({ x, y, s }: { x: number; y: number; s: number }) {
  const m = s / 9;
  const finder = (fx: number, fy: number) => (
    <g key={`${fx}-${fy}`}>
      <rect x={x + fx * m} y={y + fy * m} width={3 * m} height={3 * m} rx={m * 0.4} fill="#0e1b4d" />
      <rect x={x + (fx + 0.8) * m} y={y + (fy + 0.8) * m} width={1.4 * m} height={1.4 * m} fill="#fff" />
    </g>
  );
  const dots: [number, number][] = [[4, 0], [5, 1], [4, 2], [6, 4], [4, 4], [5, 5], [7, 5], [0, 4], [2, 5], [4, 6], [6, 6], [5, 7], [7, 7], [4, 8], [8, 8], [6, 8], [1, 4], [8, 4]];
  return (
    <g>
      <rect x={x - m * 0.6} y={y - m * 0.6} width={s + m * 1.2} height={s + m * 1.2} rx={m} fill="#fff" />
      {finder(0, 0)}{finder(6, 0)}{finder(0, 6)}
      {dots.map(([dx, dy]) => <rect key={`${dx}.${dy}`} x={x + dx * m} y={y + dy * m} width={m * 0.9} height={m * 0.9} rx={m * 0.2} fill="#0e1b4d" />)}
    </g>
  );
}

/** A tagged box on a shelf (decorative). */
function Crate({ x, y, w, h, light = false }: { x: number; y: number; w: number; h: number; light?: boolean }) {
  return (
    <g>
      <rect x={x} y={y} width={w} height={h} rx={3} fill={light ? "url(#as-box2)" : "url(#as-box)"} />
      <rect x={x + w / 2 - 4} y={y} width={8} height={h} fill="#fff" opacity=".35" />
      <rect x={x + 5} y={y + 6} width={18} height={11} rx={2} fill="#fff" />
      {[0, 3, 5, 8, 10, 13].map((d) => <rect key={d} x={x + 8 + d * 0.9} y={y + 8} width={d % 2 ? 0.8 : 1.4} height={7} fill="#0e1b4d" opacity=".75" />)}
    </g>
  );
}

/** Asset-management scene for the sign-in screen and the dashboard banner: a stocked shelf, a laptop showing an asset code, and an asset tag card. */
export function AssetScene({ className }: { className?: string }) {
  return (
    <svg className={className} viewBox="0 0 420 300" aria-hidden preserveAspectRatio="xMidYMax meet">
      <defs>
        <linearGradient id="as-box" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stopColor="#bcd7fb" /><stop offset="1" stopColor="#8db6ec" /></linearGradient>
        <linearGradient id="as-box2" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stopColor="#e3eeff" /><stop offset="1" stopColor="#b6d1f5" /></linearGradient>
        <linearGradient id="as-scr" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stopColor="#2a7bff" /><stop offset="1" stopColor="#0b4fc0" /></linearGradient>
        <filter id="as-sh" x="-20%" y="-20%" width="140%" height="160%"><feDropShadow dx="0" dy="6" stdDeviation="7" floodColor="#1e46a0" floodOpacity=".16" /></filter>
      </defs>
      <ellipse cx="210" cy="288" rx="200" ry="10" fill="#0b62e6" opacity=".08" />
      {/* shelf */}
      <rect x="22" y="64" width="7" height="222" rx="2" fill="#86ade0" />
      <rect x="163" y="64" width="7" height="222" rx="2" fill="#86ade0" />
      <Crate x={36} y={84} w={58} h={44} /><Crate x={100} y={98} w={56} h={30} light />
      <Crate x={36} y={152} w={46} h={52} light /><Crate x={88} y={166} w={68} h={38} />
      <Crate x={40} y={238} w={62} h={44} /><Crate x={108} y={252} w={48} h={30} light />
      {[128, 204, 282].map((y) => <rect key={y} x="18" y={y} width="156" height="6" rx="2" fill="#a5c4ea" />)}
      {/* laptop */}
      <g filter="url(#as-sh)">
        <rect x="204" y="168" width="134" height="90" rx="7" fill="#23375f" />
        <rect x="210" y="174" width="122" height="78" rx="3" fill="url(#as-scr)" />
        <QrBlock x={220} y={186} s={40} />
        <rect x="272" y="190" width="48" height="6" rx="3" fill="#fff" opacity=".9" />
        <rect x="272" y="202" width="36" height="5" rx="2.5" fill="#fff" opacity=".55" />
        <rect x="272" y="216" width="30" height="11" rx="5.5" fill="#16a37f" />
        <rect x="224" y="238" width="96" height="4" rx="2" fill="#fff" opacity=".35" />
        <path d="M190 258 H352 L364 282 H178 Z" fill="#cad9ee" />
        <rect x="252" y="264" width="38" height="5" rx="2.5" fill="#a8bfdf" />
      </g>
      {/* asset tag card */}
      <g filter="url(#as-sh)" transform="rotate(5 336 86)">
        <rect x="270" y="38" width="134" height="96" rx="12" fill="#fff" stroke="#d6e4fa" />
        <circle cx="390" cy="52" r="4" fill="none" stroke="#a5c4ea" strokeWidth="2" />
        <QrBlock x={284} y={56} s={36} />
        <rect x="332" y="58" width="56" height="7" rx="3.5" fill="#0e1b4d" />
        <rect x="332" y="71" width="40" height="5" rx="2.5" fill="#8a9bbb" />
        <rect x="332" y="84" width="44" height="13" rx="6.5" fill="#d9f5ef" />
        <circle cx="340" cy="90.5" r="2.6" fill="#16a37f" />
        <rect x="346" y="88" width="24" height="5" rx="2.5" fill="#16a37f" />
        <rect x="284" y="112" width="106" height="4" rx="2" fill="#e3e9f4" />
      </g>
      {/* the tag links to its record */}
      <path d="M318 140 C 316 156, 300 160, 290 168" fill="none" stroke="#0b62e6" strokeWidth="2" strokeDasharray="4 5" strokeLinecap="round" opacity=".55" />
    </svg>
  );
}
