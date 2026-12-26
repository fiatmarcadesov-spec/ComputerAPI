using System;
using UnityEngine;

namespace ComputerAPI
{
    /// <summary>
    /// Software pixel framebuffer backed by a Unity <see cref="Texture2D"/>.
    /// Uses standard top-left origin: (0, 0) is the top-left corner of the screen.
    /// </summary>
    public sealed class Framebuffer : IDisposable
    {
        public int Width { get; private set; }
        public int Height { get; private set; }
        public Texture2D Texture { get; private set; }

        private Color32[] _pixels;
        private bool _dirty;
        private bool _clipActive;
        private int _clipX0, _clipY0, _clipX1, _clipY1;

        public void SetClipRect(int x, int y, int w, int h)
        {
            _clipActive = true;
            _clipX0 = x < 0 ? 0 : x;
            _clipY0 = y < 0 ? 0 : y;
            _clipX1 = x + w > Width ? Width : x + w;
            _clipY1 = y + h > Height ? Height : y + h;
        }

        public void ResetClipRect()
        {
            _clipActive = false;
        }

        public Framebuffer(int width, int height, bool pointFilter)
        {
            Resize(width, height, pointFilter);
        }

        public void Resize(int width, int height, bool pointFilter)
        {
            if (width < 1) width = 1;
            if (height < 1) height = 1;

            if (Texture != null && Width == width && Height == height)
            {
                Texture.filterMode = pointFilter ? FilterMode.Point : FilterMode.Bilinear;
                return;
            }

            if (Texture != null)
            {
                UnityEngine.Object.Destroy(Texture);
            }

            Width = width;
            Height = height;
            _pixels = new Color32[width * height];

            Texture = new Texture2D(width, height, TextureFormat.ARGB32, false);
            Texture.filterMode = pointFilter ? FilterMode.Point : FilterMode.Bilinear;
            Texture.wrapMode = TextureWrapMode.Clamp;
            _dirty = true;
        }

        /// <summary>Direct access to the underlying pixel array (Unity bottom-up row order).</summary>
        public Color32[] RawPixels
        {
            get
            {
                _dirty = true;
                return _pixels;
            }
        }

        public void Clear(Color32 color)
        {
            for (int i = 0; i < _pixels.Length; i++)
            {
                _pixels[i] = color;
            }
            _dirty = true;
        }

        public void SetPixel(int x, int y, Color32 color)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            if (_clipActive && (x < _clipX0 || y < _clipY0 || x >= _clipX1 || y >= _clipY1)) return;
            int py = (Height - 1) - y;
            _pixels[py * Width + x] = color;
            _dirty = true;
        }

        public Color32 GetPixel(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return new Color32(0, 0, 0, 255);
            int py = (Height - 1) - y;
            return _pixels[py * Width + x];
        }

        public void FillRect(int x, int y, int w, int h, Color32 color)
        {
            if (w <= 0 || h <= 0) return;
            int x0 = x < 0 ? 0 : x;
            int y0 = y < 0 ? 0 : y;
            int x1 = x + w > Width ? Width : x + w;
            int y1 = y + h > Height ? Height : y + h;
            if (_clipActive)
            {
                if (x0 < _clipX0) x0 = _clipX0;
                if (y0 < _clipY0) y0 = _clipY0;
                if (x1 > _clipX1) x1 = _clipX1;
                if (y1 > _clipY1) y1 = _clipY1;
            }
            if (x0 >= x1 || y0 >= y1) return;

            for (int yy = y0; yy < y1; yy++)
            {
                int row = ((Height - 1) - yy) * Width;
                for (int xx = x0; xx < x1; xx++)
                {
                    _pixels[row + xx] = color;
                }
            }
            _dirty = true;
        }

        public void DrawRect(int x, int y, int w, int h, Color32 color)
        {
            if (w <= 0 || h <= 0) return;
            FillRect(x, y, w, 1, color);
            FillRect(x, y + h - 1, w, 1, color);
            FillRect(x, y, 1, h, color);
            FillRect(x + w - 1, y, 1, h, color);
        }

        /// <summary>Draws a 1px alternating checkerboard dither (authentic Win 3.1 scrollbar track).</summary>
        public void FillDitherRect(int x, int y, int w, int h, Color32 a, Color32 b)
        {
            int x0 = x < 0 ? 0 : x;
            int y0 = y < 0 ? 0 : y;
            int x1 = x + w > Width ? Width : x + w;
            int y1 = y + h > Height ? Height : y + h;
            if (_clipActive)
            {
                if (x0 < _clipX0) x0 = _clipX0;
                if (y0 < _clipY0) y0 = _clipY0;
                if (x1 > _clipX1) x1 = _clipX1;
                if (y1 > _clipY1) y1 = _clipY1;
            }
            if (x0 >= x1 || y0 >= y1) return;
            for (int yy = y0; yy < y1; yy++)
            {
                int row = ((Height - 1) - yy) * Width;
                for (int xx = x0; xx < x1; xx++)
                {
                    _pixels[row + xx] = ((xx + yy) & 1) == 0 ? a : b;
                }
            }
            _dirty = true;
        }

        /// <summary>Draws an inverted XOR-style wireframe border for Win 3.1 window move/resize.</summary>
        public void DrawXorWireframe(int x, int y, int w, int h, int thickness)
        {
            if (thickness < 1) thickness = 1;
            for (int t = 0; t < thickness; t++)
            {
                int tx = x + t;
                int ty = y + t;
                int tw = w - t * 2;
                int th = h - t * 2;
                if (tw <= 0 || th <= 0) break;
                for (int xx = tx; xx < tx + tw; xx++)
                {
                    if (((xx + t) & 1) == 0) InvertPixel(xx, ty);
                    if (((xx + t) & 1) == 0) InvertPixel(xx, ty + th - 1);
                }
                for (int yy = ty + 1; yy < ty + th - 1; yy++)
                {
                    if (((yy + t) & 1) == 0) InvertPixel(tx, yy);
                    if (((yy + t) & 1) == 0) InvertPixel(tx + tw - 1, yy);
                }
            }
        }

        private void InvertPixel(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            int idx = ((Height - 1) - y) * Width + x;
            Color32 c = _pixels[idx];
            _pixels[idx] = new Color32((byte)(255 - c.r), (byte)(255 - c.g), (byte)(255 - c.b), 255);
            _dirty = true;
        }

        /// <summary>Draws bold bitmap text by double-striking 1px right (authentic VGA bold title bars).</summary>
        public void DrawTextBold(int x, int y, string text, Color32 color, int scale = 1)
        {
            DrawText(x, y, text, color, scale);
            DrawText(x + scale, y, text, color, scale);
        }

        /// <summary>Draws a classic Win 3.1 / 95 3D beveled box.</summary>
        public void DrawBevelRect(int x, int y, int w, int h, Color32 fill, Color32 light, Color32 shadow, bool sunken)
        {
            FillRect(x, y, w, h, fill);
            Color32 top = sunken ? shadow : light;
            Color32 bot = sunken ? light : shadow;
            FillRect(x, y, w, 1, top);
            FillRect(x, y, 1, h, top);
            FillRect(x, y + h - 1, w, 1, bot);
            FillRect(x + w - 1, y, 1, h, bot);
        }

        public void DrawLine(int x0, int y0, int x1, int y1, Color32 color)
        {
            int dx = Math.Abs(x1 - x0);
            int dy = Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;

            while (true)
            {
                SetPixel(x0, y0, color);
                if (x0 == x1 && y0 == y1) break;
                int e2 = err << 1;
                if (e2 > -dy)
                {
                    err -= dy;
                    x0 += sx;
                }
                if (e2 < dx)
                {
                    err += dx;
                    y0 += sy;
                }
            }
        }

        public void DrawCircle(int cx, int cy, int radius, Color32 color, bool filled)
        {
            int r2 = radius * radius;
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (filled)
                    {
                        if (d2 <= r2) SetPixel(cx + dx, cy + dy, color);
                    }
                    else
                    {
                        if (d2 <= r2 && d2 >= (radius - 1) * (radius - 1)) SetPixel(cx + dx, cy + dy, color);
                    }
                }
            }
        }

        public void DrawText(int x, int y, string text, Color32 color, int scale = 1)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (scale < 1) scale = 1;

            int cx = x;
            int cy = y;
            int stepX = 8 * scale;
            int stepY = 10 * scale;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    cx = x;
                    cy += stepY;
                    continue;
                }

                for (int row = 0; row < 8; row++)
                {
                    byte bits = BitmapFont8x8.GetRow(ch, row);
                    if (bits == 0) continue;
                    for (int col = 0; col < 8; col++)
                    {
                        if ((bits & (0x80 >> col)) != 0)
                        {
                            if (scale == 1)
                            {
                                SetPixel(cx + col, cy + row, color);
                            }
                            else
                            {
                                FillRect(cx + col * scale, cy + row * scale, scale, scale, color);
                            }
                        }
                    }
                }
                cx += stepX;
            }
        }

        /// <summary>Draws a simple 10x14 classic arrow cursor at (x, y).</summary>
        public void DrawCursor(int x, int y)
        {
            string[] mask = new string[]
            {
                "B.........",
                "BB........",
                "BWB.......",
                "BWWB......",
                "BWWWB.....",
                "BWWWWB....",
                "BWWWWWB...",
                "BWWWWWWB..",
                "BWWWWWWWB.",
                "BWWBBBBBB.",
                "BWBWB.....",
                "BB.BWB....",
                "B...BWB...",
                ".....BB..."
            };
            Color32 black = new Color32(0, 0, 0, 255);
            Color32 white = new Color32(255, 255, 255, 255);
            for (int r = 0; r < mask.Length; r++)
            {
                string line = mask[r];
                for (int c = 0; c < line.Length; c++)
                {
                    if (line[c] == 'B') SetPixel(x + c, y + r, black);
                    else if (line[c] == 'W') SetPixel(x + c, y + r, white);
                }
            }
        }

        /// <summary>Blits an RGBA/Color32 buffer in top-left order with optional alpha skipping.</summary>
        public void Blit(int dstX, int dstY, int srcW, int srcH, Color32[] srcPixels, bool alphaTest)
        {
            if (srcPixels == null || srcW <= 0 || srcH <= 0) return;
            for (int y = 0; y < srcH; y++)
            {
                int ty = dstY + y;
                if (ty < 0 || ty >= Height) continue;
                int srcRow = y * srcW;
                int dstRow = ((Height - 1) - ty) * Width;
                for (int x = 0; x < srcW; x++)
                {
                    int tx = dstX + x;
                    if (tx < 0 || tx >= Width) continue;
                    Color32 col = srcPixels[srcRow + x];
                    if (alphaTest && col.a < 128) continue;
                    _pixels[dstRow + tx] = col;
                }
            }
            _dirty = true;
        }

        /// <summary>Uploads modified pixels to the GPU texture.</summary>
        public void Present()
        {
            if (!_dirty || Texture == null) return;
            Texture.SetPixels32(_pixels);
            Texture.Apply(false);
            _dirty = false;
        }

        public void Dispose()
        {
            if (Texture != null)
            {
                UnityEngine.Object.Destroy(Texture);
                Texture = null;
            }
        }
    }
}
