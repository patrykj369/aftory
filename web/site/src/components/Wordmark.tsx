// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The site's wordmark: "aftory" with Afi peeking over the "o", the same idea
// as the giant word in the footer, at any size. Sizes are in em, so the
// wordmark follows the font size of wherever it sits. The Afi is clipped at
// the top of the "o", so it looks as if it sits behind the letter.
import AfiFigure, { type Face } from './AfiFigure';

export default function Wordmark({ shadeId, face = 'idle', blink = true, className = '' }: { shadeId: string; face?: Face; blink?: boolean; className?: string }) {
  return (
    <span className={`wm ${className}`}>
      aft<span className="wm__o">o<span className="wm__peek" aria-hidden="true">
        <span className="wm__afi" data-face={face}><AfiFigure shadeId={shadeId} blink={blink} /></span>
      </span></span>ry
    </span>
  );
}
