/* Thin anti-aliased lines drawn straight into a pixel buffer.

   Lines get fainter with their distance, so each has a strength of its own. The canvas API needs one stroke per
   strength: for 20,000 lines of 6 (25) pixels that took 23 (36) ms on a software canvas, this takes 7 (20) ms.
   Without the shading there would be no gain: one path per part took 6 (10) ms. It also makes the pixels testable
   without a browser. Labels and marks still use the canvas API. */

class Raster {
  constructor(context) { this.context = context; }

  resize(width, height) {
    this.width = width;
    this.height = height;
    this.image = this.context.createImageData(width, height);
    this.words = new Uint32Array(this.image.data.buffer);
  }

  clear([r, g, b]) { this.words.fill((255 << 24 | b << 16 | g << 8 | r) >>> 0); }

  show() { this.context.putImageData(this.image, 0, 0); }

  /** One line. `alpha` 0..1. `dashed` leaves gaps, so a second model differs in more than colour.
      Plain numbers instead of a colour array: this runs up to a million times per picture. */
  line(x0, y0, x1, y1, r, g, b, alpha, dashed) {
    const dx = x1 - x0, dy = y1 - y0;
    if (dx - dx + dy - dy !== 0) return;                                 // NaN or infinite: not evaluated, not drawn
    // Keep the part inside the picture. The margin leaves room for the second pixel of the anti-aliasing.
    const right = this.width - 3, bottom = this.height - 3;
    let from = 0, to = 1;
    if (x0 < 1 || x1 < 1 || y0 < 1 || y1 < 1 || x0 > right || x1 > right || y0 > bottom || y1 > bottom) {
      for (const [p, q] of [[-dx, x0 - 1], [dx, right - x0], [-dy, y0 - 1], [dy, bottom - y0]]) {
        if (p === 0) { if (q < 0) return; continue; }
        if (p < 0) from = Math.max(from, q / p); else to = Math.min(to, q / p);
      }
      if (from > to) return;
    }
    const steep = Math.abs(dy) > Math.abs(dx);
    let a = steep ? y0 + from * dy : x0 + from * dx, v = steep ? x0 + from * dx : y0 + from * dy;
    let end = steep ? y0 + to * dy : x0 + to * dx, w = steep ? x0 + to * dx : y0 + to * dy;
    if (a > end) [a, v, end, w] = [end, w, a, v];
    const slope = end > a ? (w - v) / (end - a) : 0, first = Math.round(a), last = Math.round(end);
    const along = steep ? 4 * this.width : 4, across = steep ? 4 : 4 * this.width, p = this.image.data;
    if (first === last) alpha *= Math.max(0.25, end - a);                // shorter than a pixel: draw it fainter
    v += (first - a) * slope;
    for (let u = first; u <= last; u++, v += slope) {
      if (dashed && (u >> 2) % 2) continue;
      const cell = Math.floor(v), second = alpha * (v - cell), main = alpha - second, i = u * along + cell * across, j = i + across;
      p[i] += (r - p[i]) * main; p[i + 1] += (g - p[i + 1]) * main; p[i + 2] += (b - p[i + 2]) * main;
      p[j] += (r - p[j]) * second; p[j + 1] += (g - p[j + 1]) * second; p[j + 2] += (b - p[j + 2]) * second;
    }
  }

  /** A small square, for points that belong to no line. */
  dot(x, y, size, r, g, b, alpha) {
    if (!(x > size && y > size && x < this.width - size - 1 && y < this.height - size - 1)) return;
    const p = this.image.data, left = Math.round(x - size / 2), top = Math.round(y - size / 2);
    for (let row = 0; row < size; row++) for (let column = 0; column < size; column++) {
      const i = 4 * ((top + row) * this.width + left + column);
      p[i] += (r - p[i]) * alpha; p[i + 1] += (g - p[i + 1]) * alpha; p[i + 2] += (b - p[i + 2]) * alpha;
    }
  }
}

if (typeof module !== "undefined") module.exports = {Raster};
