using System.Runtime.InteropServices;
using System.Text;

namespace Divi;

/// <summary>
/// Draws a <see cref="Mesh"/> with the graphics card (Direct3D 11, part of Windows), into a see-through window
/// or into memory. One thread at a time. Anything that goes wrong is a <see cref="COMException"/>.
/// </summary>
internal sealed unsafe class Painter : IDisposable
{
    private const int Bgra = 87, Samples = 4;

    private const string Shaders = """
        Texture2D window : register(t0);
        Texture2D label : register(t1);
        SamplerState smoothly : register(s0);
        struct Corner { float4 at : P; float4 color : C; float4 box : B; float4 kind : K; };
        struct Dot { float4 at : SV_Position; float2 uv : U; float4 color : C; float4 box : B; nointerpolation float4 kind : K; };
        Dot Place(Corner c)
        {
            Dot d;
            d.at = float4(c.at.xy, 0, 1); d.uv = c.at.zw; d.color = c.color; d.box = c.box; d.kind = c.kind;
            return d;
        }
        float Outside(float2 at, float2 size, float r)
        {
            float2 q = abs(at) - size + r;
            return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
        }
        float4 Paint(Dot d) : SV_Target
        {
            float4 seen = window.Sample(smoothly, d.uv), words = label.Sample(smoothly, d.uv), blurred = window.SampleLevel(smoothly, d.uv, d.kind.w);
            float far = Outside(d.box.xy, d.box.zw, d.kind.x), what = d.kind.z;
            if (what > 2.5 && what < 3.5) // A shadow: soft outside, nothing under the box itself.
                return d.color * saturate(0.5 + Outside(d.box.xy + float2(0, d.kind.w), d.box.zw, d.kind.x)) / (1 + exp(1.7 * far / d.kind.y));
            float4 paint = what < 0.5 ? 1 : what < 1.5 ? seen : what < 2.5 ? words : blurred;
            return paint * d.color * (d.box.z < 0 ? 1 : saturate(0.5 - far / d.kind.y));
        }
        """;

    private IntPtr _device, _context, _vertexShader, _pixelShader, _layout, _blend, _raster, _sampler, _vertices;
    private int _room;
    // What is drawn on: a finer picture first, so edges are smooth, then the plain one.
    private IntPtr _fine, _fineView, _swap, _screen, _composition, _target, _visual, _plain, _readable;
    private int _width, _height;

    /// <summary>A picture on the graphics card.</summary>
    public sealed class Picture : IDisposable
    {
        internal IntPtr Texture, View;
        public void Dispose() { Drop(ref View); Drop(ref Texture); }
    }

    public Painter()
    {
        try
        {
            // 1 = the graphics card, 5 = Windows' own way without one.
            int result = -1;
            foreach (int kind in (ReadOnlySpan<int>)[1, 5])
                if ((result = D3D11CreateDevice(0, kind, 0, 0x20, 0, 0, 7, out _device, out _, out _context)) >= 0) break;
            Check(result);

            IntPtr first = Compile("Place", "vs_4_0"), second = Compile("Paint", "ps_4_0");
            try
            {
                IntPtr made;
                Check(((delegate* unmanaged<IntPtr, IntPtr, nint, IntPtr, IntPtr*, int>)Of(_device, 12))(_device, Bytes(first), Length(first), 0, &made)); _vertexShader = made;
                Check(((delegate* unmanaged<IntPtr, IntPtr, nint, IntPtr, IntPtr*, int>)Of(_device, 15))(_device, Bytes(second), Length(second), 0, &made)); _pixelShader = made;
                fixed (byte* names = "P\0C\0B\0K\0"u8)
                {
                    var parts = stackalloc Element[4];
                    for (int i = 0; i < 4; i++) parts[i] = new() { Name = names + i * 2, Format = 2, Offset = i * 16 };
                    Check(((delegate* unmanaged<IntPtr, Element*, int, IntPtr, nint, IntPtr*, int>)Of(_device, 11))(_device, parts, 4, Bytes(first), Length(first), &made)); _layout = made;
                }
            }
            finally { Drop(ref first); Drop(ref second); }

            IntPtr state;
            var blend = stackalloc int[66];
            for (int i = 0; i < 66; i++) blend[i] = 0;
            (blend[2], blend[3], blend[4], blend[5], blend[6], blend[7], blend[8], blend[9]) = (1, 2, 6, 1, 2, 6, 1, 15); // Premultiplied colours, one over the other.
            Check(((delegate* unmanaged<IntPtr, int*, IntPtr*, int>)Of(_device, 20))(_device, blend, &state)); _blend = state;
            var raster = stackalloc int[10] { 3, 1, 0, 0, 0, 0, 1, 1, 1, 0 };
            Check(((delegate* unmanaged<IntPtr, int*, IntPtr*, int>)Of(_device, 22))(_device, raster, &state)); _raster = state;
            var sampler = stackalloc int[13] { 0x55, 3, 3, 3, 0, 8, 1, 0, 0, 0, 0, 0, BitConverter.SingleToInt32Bits(float.MaxValue) };
            Check(((delegate* unmanaged<IntPtr, int*, IntPtr*, int>)Of(_device, 23))(_device, sampler, &state)); _sampler = state;
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Draws into a window from now on. It needs no surface of its own (WS_EX_NOREDIRECTIONBITMAP).</summary>
    public void UseWindow(IntPtr window, int width, int height)
    {
        LeaveSurface();
        (_width, _height) = (width, height);
        MakeFine();
        IntPtr factory = 0, dxgi = 0, made;
        try
        {
            var type = new Guid("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
            Check(CreateDXGIFactory2(0, ref type, out factory));
            var chain = stackalloc int[12] { width, height, Bgra, 0, 1, 0, 0x20, 2, 0, 3, 1, 0 };
            Check(((delegate* unmanaged<IntPtr, IntPtr, int*, IntPtr, IntPtr*, int>)Of(factory, 24))(factory, _device, chain, 0, &made)); _swap = made;
            type = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            Check(((delegate* unmanaged<IntPtr, int, Guid*, IntPtr*, int>)Of(_swap, 9))(_swap, 0, &type, &made)); _screen = made;

            type = new("77db970f-6276-48ba-ba28-070143b4392c");
            Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Of(_device, 0))(_device, &type, &made)); dxgi = made;
            ((delegate* unmanaged<IntPtr, int, int>)Of(dxgi, 12))(dxgi, 1); // Never more than one picture waiting.
            type = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
            Check(DCompositionCreateDevice(dxgi, ref type, out _composition));
            Check(((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr*, int>)Of(_composition, 6))(_composition, window, 1, &made)); _target = made;
            Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Of(_composition, 7))(_composition, &made)); _visual = made;
            Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Of(_visual, 15))(_visual, _swap));
            Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Of(_target, 3))(_target, _visual));
            Check(((delegate* unmanaged<IntPtr, int>)Of(_composition, 3))(_composition));
        }
        finally { Drop(ref factory); Drop(ref dxgi); }
    }

    /// <summary>Draws into memory from now on.</summary>
    public void UseMemory(int width, int height)
    {
        if (_plain != 0 && (width, height) == (_width, _height)) return;
        LeaveSurface();
        (_width, _height) = (width, height);
        MakeFine();
        _plain = Texture(width, height, 1, 1, 0, 0x20, 0, 0);
        _readable = Texture(width, height, 1, 1, 3, 0, 0x20000, 0);
    }

    /// <summary>Gives back the memory for the screen, which is a lot on a large one.</summary>
    public void LeaveSurface()
    {
        if (_context != 0) ((delegate* unmanaged<IntPtr, int, IntPtr*, IntPtr, void>)Of(_context, 33))(_context, 0, null, 0);
        Drop(ref _visual); Drop(ref _target); Drop(ref _composition);
        Drop(ref _fineView); Drop(ref _fine); Drop(ref _screen); Drop(ref _swap); Drop(ref _plain); Drop(ref _readable);
        if (_context != 0) ((delegate* unmanaged<IntPtr, void>)Of(_context, 111))(_context);
    }

    private void MakeFine()
    {
        _fine = Texture(_width, _height, 1, Samples, 0, 0x20, 0, 0);
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Of(_device, 9))(_device, _fine, 0, &made)); _fineView = made;
    }

    private IntPtr Texture(int width, int height, int levels, int samples, int usage, int bind, int access, int misc)
    {
        IntPtr made;
        var what = stackalloc int[11] { width, height, levels, 1, Bgra, samples, 0, usage, bind, access, misc };
        Check(((delegate* unmanaged<IntPtr, int*, IntPtr, IntPtr*, int>)Of(_device, 5))(_device, what, 0, &made));
        return made;
    }

    /// <param name="pixels">Premultiplied, blue first.</param>
    /// <param name="line">Bytes from one line to the next.</param>
    public Picture Load(void* pixels, int width, int height, int line)
    {
        var picture = new Picture();
        try
        {
            picture.Texture = Texture(width, height, 0, 1, 0, 0x28, 0, 1); // With smaller and smaller copies, made by the card.
            IntPtr made;
            Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Of(_device, 7))(_device, picture.Texture, 0, &made)); picture.View = made;
            ((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, void*, int, int, void>)Of(_context, 48))(_context, picture.Texture, 0, 0, pixels, line, 0);
            ((delegate* unmanaged<IntPtr, IntPtr, void>)Of(_context, 54))(_context, picture.View);
            return picture;
        }
        catch { picture.Dispose(); throw; }
    }

    public Picture Load(byte[] pixels, int width, int height) { fixed (byte* p = pixels) return Load(p, width, height, width * 4); }

    public void Begin()
    {
        var nothing = stackalloc float[4];
        (nothing[0], nothing[1], nothing[2], nothing[3]) = (0, 0, 0, 0);
        ((delegate* unmanaged<IntPtr, IntPtr, float*, void>)Of(_context, 50))(_context, _fineView, nothing);
    }

    /// <param name="bottom">Nothing is drawn below this line.</param>
    public void Draw(Mesh mesh, Picture window, Picture label, int? bottom = null)
    {
        if (mesh.Count == 0) return;
        int size = sizeof(Corner);
        if (_vertices == 0 || _room < mesh.Count)
        {
            Drop(ref _vertices);
            _room = Math.Max(mesh.Count * 5 / 4, 6 * 1024);
            IntPtr made;
            var what = stackalloc int[6] { _room * size, 2, 1, 0x10000, 0, 0 };
            Check(((delegate* unmanaged<IntPtr, int*, IntPtr, IntPtr*, int>)Of(_device, 3))(_device, what, 0, &made)); _vertices = made;
        }
        Mapped mapped;
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, int, int, Mapped*, int>)Of(_context, 14))(_context, _vertices, 0, 4, 0, &mapped));
        var to = (Corner*)mapped.Data;
        float x = 2f / _width, y = 2f / _height;
        for (int i = 0; i < mesh.Count; i++)
        {
            to[i] = mesh.Corners[i];
            to[i].At = new(mesh.Corners[i].At.X * x - 1, 1 - mesh.Corners[i].At.Y * y);
        }
        ((delegate* unmanaged<IntPtr, IntPtr, int, void>)Of(_context, 15))(_context, _vertices, 0);

        IntPtr vertices = _vertices, target = _fineView, sampler = _sampler;
        int offset = 0;
        var views = stackalloc IntPtr[2] { window.View, label.View };
        var port = stackalloc float[6] { 0, 0, _width, _height, 0, 1 };
        var cut = stackalloc int[4] { 0, 0, _width, bottom ?? _height };
        ((delegate* unmanaged<IntPtr, IntPtr, void>)Of(_context, 17))(_context, _layout);
        ((delegate* unmanaged<IntPtr, int, int, IntPtr*, int*, int*, void>)Of(_context, 18))(_context, 0, 1, &vertices, &size, &offset);
        ((delegate* unmanaged<IntPtr, int, void>)Of(_context, 24))(_context, 4);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, int, void>)Of(_context, 11))(_context, _vertexShader, 0, 0);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, int, void>)Of(_context, 9))(_context, _pixelShader, 0, 0);
        ((delegate* unmanaged<IntPtr, int, int, IntPtr*, void>)Of(_context, 8))(_context, 0, 2, views);
        ((delegate* unmanaged<IntPtr, int, int, IntPtr*, void>)Of(_context, 10))(_context, 0, 1, &sampler);
        ((delegate* unmanaged<IntPtr, IntPtr, void>)Of(_context, 43))(_context, _raster);
        ((delegate* unmanaged<IntPtr, int, float*, void>)Of(_context, 44))(_context, 1, port);
        ((delegate* unmanaged<IntPtr, int, int*, void>)Of(_context, 45))(_context, 1, cut);
        ((delegate* unmanaged<IntPtr, IntPtr, float*, uint, void>)Of(_context, 35))(_context, _blend, null, 0xFFFFFFFF);
        ((delegate* unmanaged<IntPtr, int, IntPtr*, IntPtr, void>)Of(_context, 33))(_context, 1, &target, 0);
        ((delegate* unmanaged<IntPtr, int, int, void>)Of(_context, 13))(_context, mesh.Count, 0);
    }

    private void Resolve(IntPtr to) => ((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int, int, void>)Of(_context, 57))(_context, to, 0, _fine, 0, Bgra);

    /// <summary>Shows the picture with the screen's next frame, and waits for that.</summary>
    public void Present()
    {
        Resolve(_screen);
        Check(((delegate* unmanaged<IntPtr, int, int, int>)Of(_swap, 8))(_swap, 1, 0));
    }

    /// <summary>The picture in memory, premultiplied, blue first.</summary>
    public void Read(byte[] pixels)
    {
        Resolve(_plain);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Of(_context, 47))(_context, _readable, _plain);
        Mapped mapped;
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, int, int, Mapped*, int>)Of(_context, 14))(_context, _readable, 0, 1, 0, &mapped));
        for (int y = 0; y < _height; y++) Marshal.Copy(mapped.Data + y * mapped.Line, pixels, y * _width * 4, _width * 4);
        ((delegate* unmanaged<IntPtr, IntPtr, int, void>)Of(_context, 15))(_context, _readable, 0);
    }

    public void Dispose()
    {
        LeaveSurface();
        Drop(ref _vertices); Drop(ref _sampler); Drop(ref _raster); Drop(ref _blend); Drop(ref _layout); Drop(ref _pixelShader); Drop(ref _vertexShader);
        Drop(ref _context); Drop(ref _device);
    }

    private static void* Of(IntPtr thing, int place) => (*(void***)thing)[place];
    private static void Drop(ref IntPtr thing) { if (thing != 0) Marshal.Release(thing); thing = 0; }
    private static void Check(int result) { if (result < 0) throw new COMException("Direct3D", result); }
    private static IntPtr Bytes(IntPtr blob) => ((delegate* unmanaged<IntPtr, IntPtr>)Of(blob, 3))(blob);
    private static nint Length(IntPtr blob) => ((delegate* unmanaged<IntPtr, nint>)Of(blob, 4))(blob);

    private static IntPtr Compile(string start, string kind)
    {
        byte[] text = Encoding.ASCII.GetBytes(Shaders);
        int result = D3DCompile(text, text.Length, null, 0, 0, start, kind, 1 << 15, 0, out IntPtr code, out IntPtr wrong);
        string why = wrong != 0 ? Marshal.PtrToStringAnsi(Bytes(wrong)) ?? "" : "";
        Drop(ref wrong);
        return result >= 0 ? code : throw new COMException("Shader: " + why, result);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Element { public byte* Name; public int Index, Format, Slot, Offset, Class, Step; }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public IntPtr Data; public int Line, Slice; }

    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(IntPtr adapter, int kind, IntPtr software, int flags, IntPtr levels, int count, int sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory2(int flags, ref Guid type, out IntPtr factory);
    [DllImport("dcomp.dll")] private static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid type, out IntPtr device);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte[] text, nint length, string? name, IntPtr defines, IntPtr include, string start, string kind, int flags, int more, out IntPtr code, out IntPtr errors);
}
