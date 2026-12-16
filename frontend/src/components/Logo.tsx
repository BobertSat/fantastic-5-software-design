// The approved logo (version C "Bolder navy"): "EURO [EG monogram] GLOBE" in Cinzel with "BANK" between thin gold lines
// underneath. `onDark` swaps the navy letters for white ones on the navy sidebar.
export function Logo({ size = 'medium', onDark = false }: { size?: 'small' | 'medium' | 'large'; onDark?: boolean }) {
  return (
    <span className={`logo logo-${size}${onDark ? ' logo-on-dark' : ''}`} role="img" aria-label="EuroGlobe Bank">
      <span className="logo-line" aria-hidden="true">
        <span className="logo-word logo-euro">Euro</span>
        <img src="/euroglobe-logo-192.png" alt="" />
        <span className="logo-word logo-globe">Globe</span>
      </span>
      <span className="logo-bank" aria-hidden="true">
        Bank
      </span>
    </span>
  );
}
