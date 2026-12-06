using System.Drawing.Imaging;
using Microsoft.Xna.Framework.Graphics;
using Xna = Microsoft.Xna.Framework;

namespace ZantasStudio.Gpu;

/// <summary>
/// A WinForms control drawn with MonoGame (DirectX 11). Each control owns its own <see cref="GraphicsDevice"/>
/// whose swap chain presents straight into the control's window. Subclasses draw in <see cref="DrawGpu"/>.
/// If no device can be made (no usable D3D11 adapter, remote session quirks), <see cref="GpuReady"/> stays
/// false and the control falls back to ordinary GDI+ painting through <see cref="PaintGdi"/>.
/// </summary>
public abstract class MonoGameControl : Control
{
    private GraphicsDevice? _device;
    private bool _deviceFailed;
    private Texture2D? _pixel;
    private readonly Dictionary<Bitmap, (Texture2D Tex, long Frame)> _textures = new(ReferenceEqualityComparer.Instance);
    private Texture2D? _overlayTex;
    private Bitmap? _overlayBmp;
    private long _gpuFrame;

    protected MonoGameControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }

    public GraphicsDevice? Device => _device;
    public bool GpuReady => _device != null;
    /// <summary>Why the GPU path is off, for the status bar / log; null when it is on.</summary>
    public string? GpuError { get; private set; }

    /// <summary>A 1×1 white texture for rectangles and lines.</summary>
    protected Texture2D Pixel => _pixel ??= MakePixel();

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (DesignMode || _deviceFailed) return;
        try
        {
            var pp = new PresentationParameters
            {
                BackBufferWidth = Math.Max(1, ClientSize.Width),
                BackBufferHeight = Math.Max(1, ClientSize.Height),
                BackBufferFormat = SurfaceFormat.Color,
                DepthStencilFormat = DepthFormat.None,
                DeviceWindowHandle = Handle,
                PresentationInterval = PresentInterval.Immediate,
                IsFullScreen = false,
            };
            _device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile.HiDef, pp);
        }
        catch (Exception ex)
        {
            _deviceFailed = true;
            _device = null;
            GpuError = ex.Message;
            // The GDI path needs double buffering to avoid flicker.
            SetStyle(ControlStyles.Opaque, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        DisposeGpu();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DisposeGpu();
        _overlayBmp?.Dispose();
        _overlayBmp = null;
        base.Dispose(disposing);
    }

    private void DisposeGpu()
    {
        foreach (var t in _textures.Values) t.Tex.Dispose();
        _textures.Clear();
        _overlayTex?.Dispose(); _overlayTex = null;
        _pixel?.Dispose(); _pixel = null;
        _device?.Dispose(); _device = null;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (!GpuReady) base.OnPaintBackground(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_device == null) { PaintGdi(e.Graphics); return; }
        try
        {
            EnsureBackBuffer();
            _gpuFrame++;
            DrawGpu(_device);
            _device.Present();
            EvictTextures();
        }
        catch (Exception ex) when (ex is SharpDX.SharpDXException or NoSuitableGraphicsDeviceException or InvalidOperationException)
        {
            // Device lost (driver reset, GPU removed): drop to GDI for the rest of the session.
            GpuError = ex.Message;
            DisposeGpu();
            _deviceFailed = true;
            SetStyle(ControlStyles.Opaque, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            Invalidate();
        }
    }

    private void EnsureBackBuffer()
    {
        var pp = _device!.PresentationParameters;
        int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
        if (pp.BackBufferWidth == w && pp.BackBufferHeight == h) return;
        pp.BackBufferWidth = w;
        pp.BackBufferHeight = h;
        _device.Reset(pp);
    }

    /// <summary>Draws one frame with the device; the back buffer is the control's client size.</summary>
    protected abstract void DrawGpu(GraphicsDevice device);

    /// <summary>Paints with GDI+ when there is no GPU device.</summary>
    protected abstract void PaintGdi(Graphics g);

    // ---- textures ----

    /// <summary>
    /// The GPU copy of a GDI+ bitmap, uploaded once and kept while the bitmap keeps being drawn. Bitmaps handed
    /// here must not change after their first upload (Topo's room images and sprites are immutable once made).
    /// </summary>
    protected Texture2D? TextureOf(Bitmap? bmp)
    {
        if (bmp == null || _device == null) return null;
        if (_textures.TryGetValue(bmp, out var e))
        {
            _textures[bmp] = (e.Tex, _gpuFrame);
            return e.Tex;
        }
        Texture2D tex;
        try { tex = Upload(bmp, null); }
        catch (ArgumentException) { return null; }   // disposed bitmap
        catch (InvalidOperationException) { return null; } // in use by a worker thread; try again next frame
        _textures[bmp] = (tex, _gpuFrame);
        return tex;
    }

    private void EvictTextures()
    {
        if (_textures.Count < 64) return;
        foreach (var kv in _textures.Where(kv => kv.Value.Frame < _gpuFrame - 120).ToList())
        {
            kv.Value.Tex.Dispose();
            _textures.Remove(kv.Key);
        }
    }

    /// <summary>Copies a bitmap into a texture as premultiplied BGRA (draw it with <see cref="BlendState.AlphaBlend"/>).</summary>
    private Texture2D Upload(Bitmap bmp, Texture2D? reuse)
    {
        int w = bmp.Width, h = bmp.Height;
        var tex = reuse != null && reuse.Width == w && reuse.Height == h ? reuse : null;
        if (tex == null)
        {
            reuse?.Dispose();
            tex = new Texture2D(_device!, w, h, false, SurfaceFormat.Bgra32);
        }
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var bytes = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * w * 4, w * 4);
            tex.SetData(bytes);
        }
        finally { bmp.UnlockBits(data); }
        return tex;
    }

    // ---- GDI overlay ----

    /// <summary>
    /// Lets GDI+ draw on top of the GPU frame: <paramref name="draw"/> paints into a transparent client-sized
    /// bitmap, which is uploaded and drawn over everything. Used for text, dashed vector shapes and the
    /// existing Graphics-based overlays (plugins, camera replay, progression) that have no GPU version.
    /// </summary>
    protected void DrawGdiOverlay(SpriteBatch batch, Action<Graphics> draw)
    {
        int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
        if (_overlayBmp == null || _overlayBmp.Width != w || _overlayBmp.Height != h)
        {
            _overlayBmp?.Dispose();
            _overlayBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        using (var g = Graphics.FromImage(_overlayBmp))
        {
            g.Clear(Color.Transparent);
            draw(g);
        }
        _overlayTex = Upload(_overlayBmp, _overlayTex);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        batch.Draw(_overlayTex, Xna.Vector2.Zero, Xna.Color.White);
        batch.End();
    }

    // ---- primitives ----

    private Texture2D MakePixel()
    {
        var t = new Texture2D(_device!, 1, 1, false, SurfaceFormat.Color);
        t.SetData(new[] { Xna.Color.White });
        return t;
    }

    /// <summary>A GDI colour as a premultiplied MonoGame colour.</summary>
    public static Xna.Color Col(Color c) => Xna.Color.FromNonPremultiplied(c.R, c.G, c.B, c.A);

    protected void FillRect(SpriteBatch b, RectangleF r, Color c) =>
        b.Draw(Pixel, new Xna.Vector2(r.X, r.Y), null, Col(c), 0, Xna.Vector2.Zero, new Xna.Vector2(r.Width, r.Height), SpriteEffects.None, 0);

    /// <summary>Rectangle outline, <paramref name="t"/> world units thick, drawn inside-out like GDI's 1-pixel pens.</summary>
    protected void DrawRect(SpriteBatch b, RectangleF r, Color c, float t)
    {
        FillRect(b, new RectangleF(r.X, r.Y, r.Width, t), c);
        FillRect(b, new RectangleF(r.X, r.Bottom - t, r.Width, t), c);
        FillRect(b, new RectangleF(r.X, r.Y + t, t, r.Height - 2 * t), c);
        FillRect(b, new RectangleF(r.Right - t, r.Y + t, t, r.Height - 2 * t), c);
    }

    protected void DrawTex(SpriteBatch b, Texture2D tex, RectangleF dest, bool flipX = false, bool flipY = false)
    {
        var fx = (flipX ? SpriteEffects.FlipHorizontally : 0) | (flipY ? SpriteEffects.FlipVertically : 0);
        b.Draw(tex, new Xna.Vector2(dest.X, dest.Y), null, Xna.Color.White, 0, Xna.Vector2.Zero,
               new Xna.Vector2(dest.Width / tex.Width, dest.Height / tex.Height), fx, 0);
    }
}
