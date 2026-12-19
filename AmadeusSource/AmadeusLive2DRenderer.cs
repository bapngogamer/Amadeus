using System.Runtime.InteropServices;
using System.Text;

namespace AmadeusStandalone;

// ============================================================================
// Native Live2D, part 2 of 3: drawing her with OpenGL into an offscreen picture and reading
// it back (premultiplied BGRA, top row first), ready for a WPF WriteableBitmap.
// Same shaders and blending as Live2D's own OpenGL renderer (premultiplied alpha, clipping
// masks, additive / multiplicative meshes, multiply and screen colours). Masks are drawn at
// the picture's full size instead of being packed into one texture, which is simpler and
// sharper. No WPF and no Windows calls here: the caller makes the GL context current.
// ============================================================================

/// <summary>The OpenGL functions the renderer uses, loaded through the context's GetProcAddress.</summary>
internal static unsafe class GL
{
    public const uint COLOR_BUFFER_BIT = 0x4000;
    public const uint TRIANGLES = 0x0004;
    public const uint UNSIGNED_BYTE = 0x1401;
    public const uint UNSIGNED_SHORT = 0x1403;
    public const uint FLOAT = 0x1406;
    public const uint TEXTURE_2D = 0x0DE1;
    public const uint TEXTURE0 = 0x84C0;
    public const uint TEXTURE1 = 0x84C1;
    public const uint RGBA = 0x1908;
    public const uint RGBA8 = 0x8058;
    public const uint BGRA = 0x80E1;
    public const uint TEXTURE_MIN_FILTER = 0x2801;
    public const uint TEXTURE_MAG_FILTER = 0x2800;
    public const uint TEXTURE_WRAP_S = 0x2802;
    public const uint TEXTURE_WRAP_T = 0x2803;
    public const uint CLAMP_TO_EDGE = 0x812F;
    public const uint NEAREST = 0x2600;
    public const uint LINEAR = 0x2601;
    public const uint LINEAR_MIPMAP_LINEAR = 0x2703;
    public const uint BLEND = 0x0BE2;
    public const uint CULL_FACE = 0x0B44;
    public const uint DEPTH_TEST = 0x0B71;
    public const uint STENCIL_TEST = 0x0B90;
    public const uint SCISSOR_TEST = 0x0C11;
    public const uint DITHER = 0x0BD0;
    public const uint CW = 0x0900;
    public const uint BACK = 0x0405;
    public const uint ZERO = 0;
    public const uint ONE = 1;
    public const uint ONE_MINUS_SRC_COLOR = 0x0301;
    public const uint ONE_MINUS_SRC_ALPHA = 0x0303;
    public const uint DST_COLOR = 0x0306;
    public const uint FRAMEBUFFER = 0x8D40;
    public const uint READ_FRAMEBUFFER = 0x8CA8;
    public const uint DRAW_FRAMEBUFFER = 0x8CA9;
    public const uint RENDERBUFFER = 0x8D41;
    public const uint COLOR_ATTACHMENT0 = 0x8CE0;
    public const uint FRAMEBUFFER_COMPLETE = 0x8CD5;
    public const uint ARRAY_BUFFER = 0x8892;
    public const uint ELEMENT_ARRAY_BUFFER = 0x8893;
    public const uint STATIC_DRAW = 0x88E4;
    public const uint STREAM_DRAW = 0x88E0;
    public const uint VERTEX_SHADER = 0x8B31;
    public const uint FRAGMENT_SHADER = 0x8B30;
    public const uint COMPILE_STATUS = 0x8B81;
    public const uint LINK_STATUS = 0x8B82;
    public const uint VENDOR = 0x1F00;
    public const uint RENDERER = 0x1F01;
    public const uint VERSION = 0x1F02;
    public const uint PACK_ALIGNMENT = 0x0D05;
    public const uint UNPACK_ALIGNMENT = 0x0CF5;
    public const uint MAX_SAMPLES = 0x8D57;
    public const uint MAX_TEXTURE_SIZE = 0x0D33;
    public const uint MAX_RENDERBUFFER_SIZE = 0x84E8;
    public const uint PIXEL_PACK_BUFFER = 0x88EB;
    public const uint STREAM_READ = 0x88E1;
    public const uint READ_ONLY = 0x88B8;

    public static delegate* unmanaged<uint, byte*> GetString;
    public static delegate* unmanaged<uint> GetError;
    public static delegate* unmanaged<uint, int*, void> GetIntegerv;
    public static delegate* unmanaged<int, int, int, int, void> Viewport;
    public static delegate* unmanaged<float, float, float, float, void> ClearColor;
    public static delegate* unmanaged<uint, void> Clear;
    public static delegate* unmanaged<uint, void> Enable;
    public static delegate* unmanaged<uint, void> Disable;
    public static delegate* unmanaged<uint, uint, uint, uint, void> BlendFuncSeparate;
    public static delegate* unmanaged<uint, void> FrontFace;
    public static delegate* unmanaged<uint, void> CullFace;
    public static delegate* unmanaged<byte, byte, byte, byte, void> ColorMask;
    public static delegate* unmanaged<uint, int, void> PixelStorei;
    public static delegate* unmanaged<void> Flush;
    public static delegate* unmanaged<void> Finish;

    public static delegate* unmanaged<int, uint*, void> GenTextures;
    public static delegate* unmanaged<int, uint*, void> DeleteTextures;
    public static delegate* unmanaged<uint, uint, void> BindTexture;
    public static delegate* unmanaged<uint, void> ActiveTexture;
    public static delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D;
    public static delegate* unmanaged<uint, uint, int, void> TexParameteri;
    public static delegate* unmanaged<uint, void> GenerateMipmap;

    public static delegate* unmanaged<int, uint*, void> GenFramebuffers;
    public static delegate* unmanaged<int, uint*, void> DeleteFramebuffers;
    public static delegate* unmanaged<uint, uint, void> BindFramebuffer;
    public static delegate* unmanaged<uint, uint, uint, uint, int, void> FramebufferTexture2D;
    public static delegate* unmanaged<uint, uint> CheckFramebufferStatus;
    public static delegate* unmanaged<int, uint*, void> GenRenderbuffers;
    public static delegate* unmanaged<int, uint*, void> DeleteRenderbuffers;
    public static delegate* unmanaged<uint, uint, void> BindRenderbuffer;
    public static delegate* unmanaged<uint, int, uint, int, int, void> RenderbufferStorageMultisample;
    public static delegate* unmanaged<uint, uint, uint, uint, void> FramebufferRenderbuffer;
    public static delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> BlitFramebuffer;

    public static delegate* unmanaged<int, uint*, void> GenBuffers;
    public static delegate* unmanaged<int, uint*, void> DeleteBuffers;
    public static delegate* unmanaged<uint, uint, void> BindBuffer;
    public static delegate* unmanaged<uint, nint, void*, uint, void> BufferData;
    public static delegate* unmanaged<uint, nint, nint, void*, void> BufferSubData;
    public static delegate* unmanaged<uint, uint, void*> MapBuffer;
    public static delegate* unmanaged<uint, byte> UnmapBuffer;
    public static delegate* unmanaged<int, uint*, void> GenVertexArrays;    // May be null (GL 2)
    public static delegate* unmanaged<int, uint*, void> DeleteVertexArrays;
    public static delegate* unmanaged<uint, void> BindVertexArray;

    public static delegate* unmanaged<uint, uint> CreateShader;
    public static delegate* unmanaged<uint, void> DeleteShader;
    public static delegate* unmanaged<uint, int, byte**, int*, void> ShaderSource;
    public static delegate* unmanaged<uint, void> CompileShader;
    public static delegate* unmanaged<uint, uint, int*, void> GetShaderiv;
    public static delegate* unmanaged<uint, int, int*, byte*, void> GetShaderInfoLog;
    public static delegate* unmanaged<uint> CreateProgram;
    public static delegate* unmanaged<uint, void> DeleteProgram;
    public static delegate* unmanaged<uint, uint, void> AttachShader;
    public static delegate* unmanaged<uint, uint, byte*, void> BindAttribLocation;
    public static delegate* unmanaged<uint, void> LinkProgram;
    public static delegate* unmanaged<uint, uint, int*, void> GetProgramiv;
    public static delegate* unmanaged<uint, int, int*, byte*, void> GetProgramInfoLog;
    public static delegate* unmanaged<uint, void> UseProgram;
    public static delegate* unmanaged<uint, byte*, int> GetUniformLocation;
    public static delegate* unmanaged<int, int, void> Uniform1i;
    public static delegate* unmanaged<int, float, void> Uniform1f;
    public static delegate* unmanaged<int, float, float, float, float, void> Uniform4f;
    public static delegate* unmanaged<int, int, byte, float*, void> UniformMatrix4fv;
    public static delegate* unmanaged<uint, void> EnableVertexAttribArray;
    public static delegate* unmanaged<uint, int, uint, byte, int, void*, void> VertexAttribPointer;
    public static delegate* unmanaged<uint, int, uint, void*, void> DrawElements;
    public static delegate* unmanaged<int, int, int, int, uint, uint, void*, void> ReadPixels;

    /// <summary>Loads every function from the current context. Throws if one the renderer needs is missing.</summary>
    public static void Load(Func<string, IntPtr> getProc)
    {
        var missing = new List<string>();
        IntPtr Need(string name)
        {
            IntPtr p = getProc(name);
            if (p == IntPtr.Zero) missing.Add(name);
            return p;
        }

        GetString = (delegate* unmanaged<uint, byte*>)Need("glGetString");
        GetError = (delegate* unmanaged<uint>)Need("glGetError");
        GetIntegerv = (delegate* unmanaged<uint, int*, void>)Need("glGetIntegerv");
        Viewport = (delegate* unmanaged<int, int, int, int, void>)Need("glViewport");
        ClearColor = (delegate* unmanaged<float, float, float, float, void>)Need("glClearColor");
        Clear = (delegate* unmanaged<uint, void>)Need("glClear");
        Enable = (delegate* unmanaged<uint, void>)Need("glEnable");
        Disable = (delegate* unmanaged<uint, void>)Need("glDisable");
        BlendFuncSeparate = (delegate* unmanaged<uint, uint, uint, uint, void>)Need("glBlendFuncSeparate");
        FrontFace = (delegate* unmanaged<uint, void>)Need("glFrontFace");
        CullFace = (delegate* unmanaged<uint, void>)Need("glCullFace");
        ColorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)Need("glColorMask");
        PixelStorei = (delegate* unmanaged<uint, int, void>)Need("glPixelStorei");
        Flush = (delegate* unmanaged<void>)Need("glFlush");
        Finish = (delegate* unmanaged<void>)Need("glFinish");

        GenTextures = (delegate* unmanaged<int, uint*, void>)Need("glGenTextures");
        DeleteTextures = (delegate* unmanaged<int, uint*, void>)Need("glDeleteTextures");
        BindTexture = (delegate* unmanaged<uint, uint, void>)Need("glBindTexture");
        ActiveTexture = (delegate* unmanaged<uint, void>)Need("glActiveTexture");
        TexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Need("glTexImage2D");
        TexParameteri = (delegate* unmanaged<uint, uint, int, void>)Need("glTexParameteri");
        GenerateMipmap = (delegate* unmanaged<uint, void>)Need("glGenerateMipmap");

        GenFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenFramebuffers");
        DeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteFramebuffers");
        BindFramebuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindFramebuffer");
        FramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Need("glFramebufferTexture2D");
        CheckFramebufferStatus = (delegate* unmanaged<uint, uint>)Need("glCheckFramebufferStatus");
        GenRenderbuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenRenderbuffers");
        DeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteRenderbuffers");
        BindRenderbuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindRenderbuffer");
        RenderbufferStorageMultisample = (delegate* unmanaged<uint, int, uint, int, int, void>)Need("glRenderbufferStorageMultisample");
        FramebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)Need("glFramebufferRenderbuffer");
        BlitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)Need("glBlitFramebuffer");

        GenBuffers = (delegate* unmanaged<int, uint*, void>)Need("glGenBuffers");
        DeleteBuffers = (delegate* unmanaged<int, uint*, void>)Need("glDeleteBuffers");
        BindBuffer = (delegate* unmanaged<uint, uint, void>)Need("glBindBuffer");
        BufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)Need("glBufferData");
        BufferSubData = (delegate* unmanaged<uint, nint, nint, void*, void>)Need("glBufferSubData");
        MapBuffer = (delegate* unmanaged<uint, uint, void*>)Need("glMapBuffer");
        UnmapBuffer = (delegate* unmanaged<uint, byte>)Need("glUnmapBuffer");
        GenVertexArrays = (delegate* unmanaged<int, uint*, void>)getProc("glGenVertexArrays");
        DeleteVertexArrays = (delegate* unmanaged<int, uint*, void>)getProc("glDeleteVertexArrays");
        BindVertexArray = (delegate* unmanaged<uint, void>)getProc("glBindVertexArray");

        CreateShader = (delegate* unmanaged<uint, uint>)Need("glCreateShader");
        DeleteShader = (delegate* unmanaged<uint, void>)Need("glDeleteShader");
        ShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)Need("glShaderSource");
        CompileShader = (delegate* unmanaged<uint, void>)Need("glCompileShader");
        GetShaderiv = (delegate* unmanaged<uint, uint, int*, void>)Need("glGetShaderiv");
        GetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Need("glGetShaderInfoLog");
        CreateProgram = (delegate* unmanaged<uint>)Need("glCreateProgram");
        DeleteProgram = (delegate* unmanaged<uint, void>)Need("glDeleteProgram");
        AttachShader = (delegate* unmanaged<uint, uint, void>)Need("glAttachShader");
        BindAttribLocation = (delegate* unmanaged<uint, uint, byte*, void>)Need("glBindAttribLocation");
        LinkProgram = (delegate* unmanaged<uint, void>)Need("glLinkProgram");
        GetProgramiv = (delegate* unmanaged<uint, uint, int*, void>)Need("glGetProgramiv");
        GetProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Need("glGetProgramInfoLog");
        UseProgram = (delegate* unmanaged<uint, void>)Need("glUseProgram");
        GetUniformLocation = (delegate* unmanaged<uint, byte*, int>)Need("glGetUniformLocation");
        Uniform1i = (delegate* unmanaged<int, int, void>)Need("glUniform1i");
        Uniform1f = (delegate* unmanaged<int, float, void>)Need("glUniform1f");
        Uniform4f = (delegate* unmanaged<int, float, float, float, float, void>)Need("glUniform4f");
        UniformMatrix4fv = (delegate* unmanaged<int, int, byte, float*, void>)Need("glUniformMatrix4fv");
        EnableVertexAttribArray = (delegate* unmanaged<uint, void>)Need("glEnableVertexAttribArray");
        VertexAttribPointer = (delegate* unmanaged<uint, int, uint, byte, int, void*, void>)Need("glVertexAttribPointer");
        DrawElements = (delegate* unmanaged<uint, int, uint, void*, void>)Need("glDrawElements");
        ReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Need("glReadPixels");

        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"the graphics driver's OpenGL lacks {string.Join(", ", missing.Take(4))} (OpenGL 3.0 or newer is needed).");
    }

    public static string Text(uint name)
    {
        byte* s = GetString(name);
        return s == null ? "" : Marshal.PtrToStringUTF8((IntPtr)s) ?? "";
    }

    public static int Integer(uint name)
    {
        int value = 0;
        GetIntegerv(name, &value);
        return value;
    }

    /// <summary>The OpenGL version as a number, e.g. 4.6 -> 46.</summary>
    public static int VersionNumber()
    {
        string v = Text(VERSION);
        int i = 0;
        while (i < v.Length && !char.IsDigit(v[i])) i++;   // "OpenGL ES 3.2" style prefixes
        int major = 0, minor = 0;
        while (i < v.Length && char.IsDigit(v[i])) major = major * 10 + (v[i++] - '0');
        if (i < v.Length && v[i] == '.') i++;
        if (i < v.Length && char.IsDigit(v[i])) minor = v[i] - '0';
        return major * 10 + minor;
    }
}

/// <summary>A texture for the renderer: premultiplied pixels, top row first.</summary>
internal sealed record Live2DTexture(int Width, int Height, byte[] Pixels, bool Bgra);

/// <summary>
/// Draws one Live2DCharacter with OpenGL into an offscreen picture (optionally multisampled) and reads it back.
/// Create, use and dispose it on the thread whose GL context is current.
/// </summary>
internal sealed unsafe class Live2DRenderer : IDisposable
{
    private const uint PositionAttribute = 0;
    private const uint UvAttribute = 1;

    private const string VertexShader = """
        #version 120
        attribute vec2 a_position;
        attribute vec2 a_texCoord;
        varying vec2 v_texCoord;
        uniform mat4 u_matrix;
        void main()
        {
            gl_Position = u_matrix * vec4(a_position, 0.0, 1.0);
            v_texCoord = vec2(a_texCoord.x, 1.0 - a_texCoord.y);
        }
        """;

    private const string VertexShaderMasked = """
        #version 120
        attribute vec2 a_position;
        attribute vec2 a_texCoord;
        varying vec2 v_texCoord;
        varying vec4 v_clipPos;
        uniform mat4 u_matrix;
        void main()
        {
            gl_Position = u_matrix * vec4(a_position, 0.0, 1.0);
            v_clipPos = gl_Position;
            v_texCoord = vec2(a_texCoord.x, 1.0 - a_texCoord.y);
        }
        """;

    // Live2D's FragShaderSrcPremultipliedAlpha
    private const string FragmentShader = """
        #version 120
        varying vec2 v_texCoord;
        uniform sampler2D s_texture0;
        uniform vec4 u_baseColor;
        uniform vec4 u_multiplyColor;
        uniform vec4 u_screenColor;
        void main()
        {
            vec4 texColor = texture2D(s_texture0, v_texCoord);
            texColor.rgb = texColor.rgb * u_multiplyColor.rgb;
            texColor.rgb = (texColor.rgb + u_screenColor.rgb * texColor.a) - (texColor.rgb * u_screenColor.rgb);
            gl_FragColor = texColor * u_baseColor;
        }
        """;

    // Live2D's FragShaderSrcMask(Inverted)PremultipliedAlpha; the mask covers the whole picture, so it's read at the pixel itself
    private const string FragmentShaderMasked = """
        #version 120
        varying vec2 v_texCoord;
        varying vec4 v_clipPos;
        uniform sampler2D s_texture0;
        uniform sampler2D s_texture1;
        uniform vec4 u_channelFlag;
        uniform vec4 u_baseColor;
        uniform vec4 u_multiplyColor;
        uniform vec4 u_screenColor;
        uniform float u_invert;
        void main()
        {
            vec4 texColor = texture2D(s_texture0, v_texCoord);
            texColor.rgb = texColor.rgb * u_multiplyColor.rgb;
            texColor.rgb = (texColor.rgb + u_screenColor.rgb * texColor.a) - (texColor.rgb * u_screenColor.rgb);
            vec4 col_formask = texColor * u_baseColor;
            vec2 maskPos = (v_clipPos.xy / v_clipPos.w) * 0.5 + 0.5;
            vec4 clipMask = (1.0 - texture2D(s_texture1, maskPos)) * u_channelFlag;
            float maskVal = clipMask.r + clipMask.g + clipMask.b + clipMask.a;
            gl_FragColor = col_formask * mix(maskVal, 1.0 - maskVal, u_invert);
        }
        """;

    // Live2D's FragShaderSrcSetupMask (the mask covers the whole picture, so no layout bounds)
    private const string FragmentShaderSetupMask = """
        #version 120
        varying vec2 v_texCoord;
        uniform sampler2D s_texture0;
        uniform vec4 u_channelFlag;
        void main()
        {
            gl_FragColor = u_channelFlag * texture2D(s_texture0, v_texCoord).a;
        }
        """;

    private sealed class Program
    {
        public uint Id;
        public int Matrix, Texture0, Texture1, BaseColor, MultiplyColor, ScreenColor, ChannelFlag, Invert;
    }

    // Drawables that share the same masks share one mask (one colour channel of a mask texture)
    private sealed class MaskContext
    {
        public int[] MaskDrawables = Array.Empty<int>();
        public int Texture;   // Which mask texture
        public int Channel;   // 0 = R, 1 = G, 2 = B, 3 = A
        public bool Used;     // Some visible drawable needs it this frame
    }

    private enum Blend { Normal, Additive, Multiplicative }

    private readonly Live2DCharacter _character;
    private readonly Live2DCoreModel _model;
    private readonly Program _normal, _masked, _setupMask;
    private readonly uint[] _textures;
    private uint _vertexArray;
    private readonly uint _positionBuffer, _uvBuffer, _indexBuffer;
    private readonly int[] _vertexOffsets;   // Per drawable, in vertices
    private readonly int[] _indexOffsets;    // Per drawable, in indices
    private readonly int _vertexTotal;
    private readonly MaskContext?[] _contextOf;   // Per drawable (null = no mask)
    private readonly List<MaskContext> _contexts = new();
    private readonly Blend[] _blend;
    private readonly int[] _sorted;
    private readonly int _requestedSamples;
    private bool _warnedBlend;

    // Offscreen pictures, rebuilt when the size changes
    private int _width, _height, _samples;
    private uint _resolveFramebuffer, _resolveTexture;   // What's read back
    private uint _msFramebuffer, _msRenderbuffer;        // Drawn into when multisampling (else 0)
    private uint[] _maskFramebuffers = Array.Empty<uint>();
    private uint[] _maskTextures = Array.Empty<uint>();
    private uint[] _readBuffers = Array.Empty<uint>();   // Two pixel buffers: read last frame's while this one draws
    private int _readIndex;
    private bool _readPending;

    public string Info { get; }
    public string GpuName { get; }
    public int Width => _width;
    public int Height => _height;
    public int Samples => _samples;
    public int MaxSize { get; }
    public IReadOnlyList<string> Warnings => _warnings;
    private readonly List<string> _warnings = new();

    public Live2DRenderer(Live2DCharacter character, IReadOnlyList<Live2DTexture> textures, int samples)
    {
        _character = character;
        _model = character.Model;
        var m = _model;

        int version = GL.VersionNumber();
        GpuName = GL.Text(GL.RENDERER).Trim();
        Info = $"{GpuName} ({GL.Text(GL.VENDOR)}), OpenGL {GL.Text(GL.VERSION)}";
        if (version < 30) throw new InvalidOperationException($"her picture needs OpenGL 3.0 or newer; this PC's driver has {GL.Text(GL.VERSION)}.");
        MaxSize = Math.Max(256, Math.Min(GL.Integer(GL.MAX_TEXTURE_SIZE), GL.Integer(GL.MAX_RENDERBUFFER_SIZE)));
        _requestedSamples = samples <= 1 ? 0 : Math.Min(samples, Math.Max(GL.Integer(GL.MAX_SAMPLES), 0));
        if (_requestedSamples == 1) _requestedSamples = 0;

        if (GL.GenVertexArrays != null && GL.BindVertexArray != null)
        {
            uint vao;
            GL.GenVertexArrays(1, &vao);
            _vertexArray = vao;
            GL.BindVertexArray(vao);
        }

        _normal = CreateProgram(VertexShader, FragmentShader, "normal");
        _masked = CreateProgram(VertexShaderMasked, FragmentShaderMasked, "masked");
        _setupMask = CreateProgram(VertexShader, FragmentShaderSetupMask, "mask");

        // Textures (mipmapped, like Live2D's sample app)
        _textures = new uint[textures.Count];
        for (int i = 0; i < textures.Count; i++)
        {
            var t = textures[i];
            uint id;
            GL.GenTextures(1, &id);
            _textures[i] = id;
            GL.BindTexture(GL.TEXTURE_2D, id);
            GL.PixelStorei(GL.UNPACK_ALIGNMENT, 4);
            fixed (byte* p = t.Pixels)
                GL.TexImage2D(GL.TEXTURE_2D, 0, (int)GL.RGBA8, t.Width, t.Height, 0, t.Bgra ? GL.BGRA : GL.RGBA, GL.UNSIGNED_BYTE, p);
            GL.GenerateMipmap(GL.TEXTURE_2D);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MIN_FILTER, (int)GL.LINEAR_MIPMAP_LINEAR);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MAG_FILTER, (int)GL.LINEAR);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_WRAP_S, (int)GL.CLAMP_TO_EDGE);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_WRAP_T, (int)GL.CLAMP_TO_EDGE);
        }

        // Meshes: one buffer of positions (updated every frame), one of UVs and one of indices
        int n = m.DrawableCount;
        _vertexOffsets = new int[n];
        _indexOffsets = new int[n];
        int vertices = 0, indices = 0;
        for (int i = 0; i < n; i++)
        {
            _vertexOffsets[i] = vertices;
            _indexOffsets[i] = indices;
            vertices += m.VertexCounts[i];
            indices += m.IndexCounts[i];
        }
        _vertexTotal = vertices;

        uint buffer;
        GL.GenBuffers(1, &buffer);
        _positionBuffer = buffer;
        GL.BindBuffer(GL.ARRAY_BUFFER, _positionBuffer);
        GL.BufferData(GL.ARRAY_BUFFER, Math.Max(vertices, 1) * 8, null, GL.STREAM_DRAW);

        GL.GenBuffers(1, &buffer);
        _uvBuffer = buffer;
        GL.BindBuffer(GL.ARRAY_BUFFER, _uvBuffer);
        GL.BufferData(GL.ARRAY_BUFFER, Math.Max(vertices, 1) * 8, null, GL.STATIC_DRAW);
        for (int i = 0; i < n; i++)
            if (m.VertexCounts[i] > 0)
                GL.BufferSubData(GL.ARRAY_BUFFER, _vertexOffsets[i] * 8, m.VertexCounts[i] * 8, m.VertexUvs[i]);

        GL.GenBuffers(1, &buffer);
        _indexBuffer = buffer;
        GL.BindBuffer(GL.ELEMENT_ARRAY_BUFFER, _indexBuffer);
        GL.BufferData(GL.ELEMENT_ARRAY_BUFFER, Math.Max(indices, 1) * 2, null, GL.STATIC_DRAW);
        for (int i = 0; i < n; i++)
            if (m.IndexCounts[i] > 0)
                GL.BufferSubData(GL.ELEMENT_ARRAY_BUFFER, _indexOffsets[i] * 2, m.IndexCounts[i] * 2, m.Indices[i]);

        // Blending per drawable
        _blend = new Blend[n];
        for (int i = 0; i < n; i++)
        {
            if (m.BlendModes != null)
            {
                int color = m.BlendModes[i] & 0xFF, alpha = (m.BlendModes[i] >> 8) & 0xFF;
                _blend[i] = color switch
                {
                    1 => Blend.Additive,         // AddCompatible
                    2 => Blend.Multiplicative,   // MultiplyCompatible
                    _ => Blend.Normal
                };
                if ((color > 2 || alpha != 0) && !_warnedBlend)
                {
                    _warnedBlend = true;
                    _warnings.Add("this model uses Cubism 5.3 blend modes, which are drawn as normal here.");
                }
            }
            else
            {
                byte flags = m.ConstantFlags[i];
                _blend[i] = (flags & CubismCore.BlendAdditive) != 0 ? Blend.Additive
                    : (flags & CubismCore.BlendMultiplicative) != 0 ? Blend.Multiplicative
                    : Blend.Normal;
            }
        }
        if (m.OffscreenCount > 0)
            _warnings.Add("this model uses Cubism 5.3 offscreen groups, which are drawn without their group effects here.");

        // Mask contexts: drawables with the same set of masks share one
        _contextOf = new MaskContext?[n];
        var byKey = new Dictionary<string, MaskContext>();
        for (int i = 0; i < n; i++)
        {
            int count = m.MaskCounts[i];
            if (count <= 0) continue;
            var masks = new int[count];
            for (int j = 0; j < count; j++) masks[j] = m.Masks[i][j];
            Array.Sort(masks);
            masks = masks.Where(x => x >= 0 && x < n).Distinct().ToArray();
            if (masks.Length == 0) continue;
            string key = string.Join(",", masks);
            if (!byKey.TryGetValue(key, out var context))
            {
                context = new MaskContext
                {
                    MaskDrawables = masks,
                    Texture = _contexts.Count / 4,
                    Channel = _contexts.Count % 4
                };
                byKey[key] = context;
                _contexts.Add(context);
            }
            _contextOf[i] = context;
        }
        _sorted = new int[n];

        Check("setting up");
    }

    public int MaskCount => _contexts.Count;

    private static uint CompileShader(uint type, string source, string name)
    {
        uint shader = GL.CreateShader(type);
        byte[] bytes = Encoding.UTF8.GetBytes(source);
        fixed (byte* p = bytes)
        {
            byte* sources = p;
            int length = bytes.Length;
            GL.ShaderSource(shader, 1, &sources, &length);
        }
        GL.CompileShader(shader);
        int ok;
        GL.GetShaderiv(shader, GL.COMPILE_STATUS, &ok);
        if (ok == 0)
        {
            var log = new byte[2048];
            int written;
            fixed (byte* l = log) GL.GetShaderInfoLog(shader, log.Length, &written, l);
            GL.DeleteShader(shader);
            throw new InvalidOperationException($"the graphics driver could not compile the {name} shader: {Encoding.UTF8.GetString(log, 0, Math.Max(0, written)).Trim()}");
        }
        return shader;
    }

    private static Program CreateProgram(string vertex, string fragment, string name)
    {
        uint vs = CompileShader(GL.VERTEX_SHADER, vertex, name);
        uint fs = CompileShader(GL.FRAGMENT_SHADER, fragment, name);
        uint program = GL.CreateProgram();
        GL.AttachShader(program, vs);
        GL.AttachShader(program, fs);
        fixed (byte* a = "a_position\0"u8) GL.BindAttribLocation(program, PositionAttribute, a);
        fixed (byte* a = "a_texCoord\0"u8) GL.BindAttribLocation(program, UvAttribute, a);
        GL.LinkProgram(program);
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        int ok;
        GL.GetProgramiv(program, GL.LINK_STATUS, &ok);
        if (ok == 0)
        {
            var log = new byte[2048];
            int written;
            fixed (byte* l = log) GL.GetProgramInfoLog(program, log.Length, &written, l);
            GL.DeleteProgram(program);
            throw new InvalidOperationException($"the graphics driver could not link the {name} shader: {Encoding.UTF8.GetString(log, 0, Math.Max(0, written)).Trim()}");
        }

        int Uniform(string u)
        {
            byte[] b = Encoding.ASCII.GetBytes(u + "\0");
            fixed (byte* p = b) return GL.GetUniformLocation(program, p);
        }

        var result = new Program
        {
            Id = program,
            Matrix = Uniform("u_matrix"),
            Texture0 = Uniform("s_texture0"),
            Texture1 = Uniform("s_texture1"),
            BaseColor = Uniform("u_baseColor"),
            MultiplyColor = Uniform("u_multiplyColor"),
            ScreenColor = Uniform("u_screenColor"),
            ChannelFlag = Uniform("u_channelFlag"),
            Invert = Uniform("u_invert")
        };
        GL.UseProgram(program);
        if (result.Texture0 >= 0) GL.Uniform1i(result.Texture0, 0);
        if (result.Texture1 >= 0) GL.Uniform1i(result.Texture1, 1);
        return result;
    }

    private static void Check(string what)
    {
        uint error = GL.GetError();
        if (error != 0)
        {
            while (GL.GetError() != 0) { }   // Clear the rest
            throw new InvalidOperationException($"OpenGL error 0x{error:X} while {what}.");
        }
    }

    /// <summary>Makes the picture this size (pixels). Cheap when it's already that size.</summary>
    public void Resize(int width, int height)
    {
        width = Math.Clamp(width, 1, MaxSize);
        height = Math.Clamp(height, 1, MaxSize);
        if (width == _width && height == _height && _resolveFramebuffer != 0) return;
        DeleteTargets();
        _width = width;
        _height = height;

        uint fb, tex;
        // The picture that's read back
        GL.GenTextures(1, &tex);
        _resolveTexture = tex;
        GL.BindTexture(GL.TEXTURE_2D, tex);
        GL.TexImage2D(GL.TEXTURE_2D, 0, (int)GL.RGBA8, width, height, 0, GL.RGBA, GL.UNSIGNED_BYTE, null);
        GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MIN_FILTER, (int)GL.NEAREST);
        GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MAG_FILTER, (int)GL.NEAREST);
        GL.GenFramebuffers(1, &fb);
        _resolveFramebuffer = fb;
        GL.BindFramebuffer(GL.FRAMEBUFFER, fb);
        GL.FramebufferTexture2D(GL.FRAMEBUFFER, GL.COLOR_ATTACHMENT0, GL.TEXTURE_2D, tex, 0);
        if (GL.CheckFramebufferStatus(GL.FRAMEBUFFER) != GL.FRAMEBUFFER_COMPLETE)
            throw new InvalidOperationException("the graphics driver could not make her offscreen picture.");

        // Multisampled picture she's drawn into (smooth edges)
        _samples = 0;
        if (_requestedSamples > 1)
        {
            uint rb;
            GL.GenRenderbuffers(1, &rb);
            _msRenderbuffer = rb;
            GL.BindRenderbuffer(GL.RENDERBUFFER, rb);
            GL.RenderbufferStorageMultisample(GL.RENDERBUFFER, _requestedSamples, GL.RGBA8, width, height);
            GL.GenFramebuffers(1, &fb);
            _msFramebuffer = fb;
            GL.BindFramebuffer(GL.FRAMEBUFFER, fb);
            GL.FramebufferRenderbuffer(GL.FRAMEBUFFER, GL.COLOR_ATTACHMENT0, GL.RENDERBUFFER, rb);
            if (GL.GetError() == 0 && GL.CheckFramebufferStatus(GL.FRAMEBUFFER) == GL.FRAMEBUFFER_COMPLETE)
            {
                _samples = _requestedSamples;
            }
            else
            {
                DeleteMultisample();   // Not supported here: plain picture
                _warnings.Add("smooth edges (antialias) aren't available with this driver.");
            }
        }

        // Mask pictures (four masks per texture, one per colour channel)
        int maskTextures = (_contexts.Count + 3) / 4;
        _maskTextures = new uint[maskTextures];
        _maskFramebuffers = new uint[maskTextures];
        for (int i = 0; i < maskTextures; i++)
        {
            GL.GenTextures(1, &tex);
            _maskTextures[i] = tex;
            GL.BindTexture(GL.TEXTURE_2D, tex);
            GL.TexImage2D(GL.TEXTURE_2D, 0, (int)GL.RGBA8, width, height, 0, GL.RGBA, GL.UNSIGNED_BYTE, null);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MIN_FILTER, (int)GL.LINEAR);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_MAG_FILTER, (int)GL.LINEAR);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_WRAP_S, (int)GL.CLAMP_TO_EDGE);
            GL.TexParameteri(GL.TEXTURE_2D, GL.TEXTURE_WRAP_T, (int)GL.CLAMP_TO_EDGE);
            GL.GenFramebuffers(1, &fb);
            _maskFramebuffers[i] = fb;
            GL.BindFramebuffer(GL.FRAMEBUFFER, fb);
            GL.FramebufferTexture2D(GL.FRAMEBUFFER, GL.COLOR_ATTACHMENT0, GL.TEXTURE_2D, tex, 0);
            if (GL.CheckFramebufferStatus(GL.FRAMEBUFFER) != GL.FRAMEBUFFER_COMPLETE)
                throw new InvalidOperationException("the graphics driver could not make her mask pictures.");
        }

        // Pixel buffers for reading back without waiting on the GPU
        _readBuffers = new uint[2];
        fixed (uint* rbs = _readBuffers) GL.GenBuffers(2, rbs);
        foreach (uint pb in _readBuffers)
        {
            GL.BindBuffer(GL.PIXEL_PACK_BUFFER, pb);
            GL.BufferData(GL.PIXEL_PACK_BUFFER, (nint)width * height * 4, null, GL.STREAM_READ);
        }
        GL.BindBuffer(GL.PIXEL_PACK_BUFFER, 0);
        _readPending = false;

        GL.BindFramebuffer(GL.FRAMEBUFFER, 0);
        Check("making her picture");
    }

    private void DeleteMultisample()
    {
        uint x;
        if (_msFramebuffer != 0) { x = _msFramebuffer; GL.DeleteFramebuffers(1, &x); _msFramebuffer = 0; }
        if (_msRenderbuffer != 0) { x = _msRenderbuffer; GL.DeleteRenderbuffers(1, &x); _msRenderbuffer = 0; }
        while (GL.GetError() != 0) { }
    }

    private void DeleteTargets()
    {
        uint x;
        DeleteMultisample();
        if (_resolveFramebuffer != 0) { x = _resolveFramebuffer; GL.DeleteFramebuffers(1, &x); _resolveFramebuffer = 0; }
        if (_resolveTexture != 0) { x = _resolveTexture; GL.DeleteTextures(1, &x); _resolveTexture = 0; }
        foreach (uint f in _maskFramebuffers) { x = f; GL.DeleteFramebuffers(1, &x); }
        foreach (uint t in _maskTextures) { x = t; GL.DeleteTextures(1, &x); }
        foreach (uint b in _readBuffers) { x = b; GL.DeleteBuffers(1, &x); }
        _maskFramebuffers = Array.Empty<uint>();
        _maskTextures = Array.Empty<uint>();
        _readBuffers = Array.Empty<uint>();
        _readPending = false;
        _width = _height = 0;
    }

    private void SetBlend(Blend blend)
    {
        switch (blend)
        {
            case Blend.Additive:
                GL.BlendFuncSeparate(GL.ONE, GL.ONE, GL.ZERO, GL.ONE);
                break;
            case Blend.Multiplicative:
                GL.BlendFuncSeparate(GL.DST_COLOR, GL.ONE_MINUS_SRC_ALPHA, GL.ZERO, GL.ONE);
                break;
            default:
                GL.BlendFuncSeparate(GL.ONE, GL.ONE_MINUS_SRC_ALPHA, GL.ONE, GL.ONE_MINUS_SRC_ALPHA);
                break;
        }
    }

    private void SetCulling(int drawable)
    {
        if ((_model.ConstantFlags[drawable] & CubismCore.IsDoubleSided) != 0)
            GL.Disable(GL.CULL_FACE);
        else
            GL.Enable(GL.CULL_FACE);
    }

    private void BindMeshAttributes(int i)
    {
        GL.BindBuffer(GL.ARRAY_BUFFER, _positionBuffer);
        GL.VertexAttribPointer(PositionAttribute, 2, GL.FLOAT, 0, 0, (void*)((nint)_vertexOffsets[i] * 8));
        GL.BindBuffer(GL.ARRAY_BUFFER, _uvBuffer);
        GL.VertexAttribPointer(UvAttribute, 2, GL.FLOAT, 0, 0, (void*)((nint)_vertexOffsets[i] * 8));
    }

    private void Draw(int i)
    {
        int texture = _model.TextureIndices[i];
        GL.ActiveTexture(GL.TEXTURE0);
        GL.BindTexture(GL.TEXTURE_2D, (uint)texture < (uint)_textures.Length ? _textures[texture] : 0);
        BindMeshAttributes(i);
        GL.DrawElements(GL.TRIANGLES, _model.IndexCounts[i], GL.UNSIGNED_SHORT, (void*)((nint)_indexOffsets[i] * 2));
    }

    /// <summary>Draws her as she is now (call Live2DCharacter.Update first). The matrix comes from Live2DCharacter.Matrix.</summary>
    public void Render(float[] matrix)
    {
        if (_width == 0 || _resolveFramebuffer == 0) throw new InvalidOperationException("Resize first.");
        var m = _model;
        int n = m.DrawableCount;

        if (_vertexArray != 0) GL.BindVertexArray(_vertexArray);
        GL.Disable(GL.SCISSOR_TEST);
        GL.Disable(GL.STENCIL_TEST);
        GL.Disable(GL.DEPTH_TEST);
        GL.Disable(GL.DITHER);
        GL.Enable(GL.BLEND);
        GL.ColorMask(1, 1, 1, 1);
        GL.FrontFace(GL.CW);   // Counter-clockwise in Live2D's y-up space; clockwise once y is flipped
        GL.CullFace(GL.BACK);
        GL.Viewport(0, 0, _width, _height);

        // This frame's mesh positions
        GL.BindBuffer(GL.ARRAY_BUFFER, _positionBuffer);
        GL.BufferData(GL.ARRAY_BUFFER, Math.Max(_vertexTotal, 1) * 8, null, GL.STREAM_DRAW);   // Fresh storage: no waiting on the last frame
        for (int i = 0; i < n; i++)
            if (m.VertexCounts[i] > 0)
                GL.BufferSubData(GL.ARRAY_BUFFER, (nint)_vertexOffsets[i] * 8, m.VertexCounts[i] * 8, m.VertexPositions[i]);
        GL.BindBuffer(GL.ELEMENT_ARRAY_BUFFER, _indexBuffer);
        GL.EnableVertexAttribArray(PositionAttribute);
        GL.EnableVertexAttribArray(UvAttribute);

        fixed (float* mat = matrix)
        {
            // 1. Masks: 1 = not drawn, 0 = drawn (Live2D's convention); each mask multiplies in (1 - its alpha)
            foreach (var c in _contexts) c.Used = false;
            for (int i = 0; i < n; i++)
                if (_contextOf[i] is { } c && m.IsDrawableVisible(i) && m.Opacities[i] > 0f) c.Used = true;

            if (_contexts.Count > 0)
            {
                GL.UseProgram(_setupMask.Id);
                GL.UniformMatrix4fv(_setupMask.Matrix, 1, 0, mat);
                GL.BlendFuncSeparate(GL.ZERO, GL.ONE_MINUS_SRC_COLOR, GL.ZERO, GL.ONE_MINUS_SRC_ALPHA);
                for (int t = 0; t < _maskTextures.Length; t++)
                {
                    GL.BindFramebuffer(GL.FRAMEBUFFER, _maskFramebuffers[t]);
                    GL.ClearColor(1, 1, 1, 1);
                    GL.Clear(GL.COLOR_BUFFER_BIT);
                    foreach (var c in _contexts)
                    {
                        if (c.Texture != t || !c.Used) continue;
                        GL.Uniform4f(_setupMask.ChannelFlag, c.Channel == 0 ? 1 : 0, c.Channel == 1 ? 1 : 0, c.Channel == 2 ? 1 : 0, c.Channel == 3 ? 1 : 0);
                        foreach (int mask in c.MaskDrawables)
                        {
                            if (m.IndexCounts[mask] <= 0) continue;
                            SetCulling(mask);
                            Draw(mask);
                        }
                    }
                }
            }

            // 2. Her, in Live2D's drawing order
            GL.BindFramebuffer(GL.FRAMEBUFFER, _msFramebuffer != 0 ? _msFramebuffer : _resolveFramebuffer);
            GL.ClearColor(0, 0, 0, 0);
            GL.Clear(GL.COLOR_BUFFER_BIT);

            int* order = m.RenderOrders;
            for (int i = 0; i < n; i++)
            {
                int place = order[i];
                if ((uint)place < (uint)n) _sorted[place] = i;
            }

            GL.UseProgram(_normal.Id);
            GL.UniformMatrix4fv(_normal.Matrix, 1, 0, mat);
            GL.UseProgram(_masked.Id);
            GL.UniformMatrix4fv(_masked.Matrix, 1, 0, mat);
            uint current = 0;

            for (int k = 0; k < n; k++)
            {
                int i = _sorted[k];
                if (!m.IsDrawableVisible(i)) continue;
                float opacity = m.Opacities[i];
                if (opacity <= 0f || m.IndexCounts[i] <= 0) continue;

                var context = _contextOf[i];
                var program = context is null ? _normal : _masked;
                if (program.Id != current)
                {
                    GL.UseProgram(program.Id);
                    current = program.Id;
                }
                GL.Uniform4f(program.BaseColor, opacity, opacity, opacity, opacity);   // Premultiplied
                if (m.MultiplyColors != null && m.ScreenColors != null)
                {
                    var mc = m.MultiplyColors[i];
                    var sc = m.ScreenColors[i];
                    GL.Uniform4f(program.MultiplyColor, mc.X, mc.Y, mc.Z, mc.W);
                    GL.Uniform4f(program.ScreenColor, sc.X, sc.Y, sc.Z, sc.W);
                }
                else
                {
                    GL.Uniform4f(program.MultiplyColor, 1, 1, 1, 1);
                    GL.Uniform4f(program.ScreenColor, 0, 0, 0, 1);
                }
                if (context is not null)
                {
                    GL.ActiveTexture(GL.TEXTURE1);
                    GL.BindTexture(GL.TEXTURE_2D, _maskTextures[context.Texture]);
                    GL.Uniform4f(program.ChannelFlag, context.Channel == 0 ? 1 : 0, context.Channel == 1 ? 1 : 0, context.Channel == 2 ? 1 : 0, context.Channel == 3 ? 1 : 0);
                    GL.Uniform1f(program.Invert, (m.ConstantFlags[i] & CubismCore.IsInvertedMask) != 0 ? 1f : 0f);
                }
                SetBlend(_blend[i]);
                SetCulling(i);
                Draw(i);
            }
        }

        GL.Disable(GL.CULL_FACE);
        GL.ActiveTexture(GL.TEXTURE0);

        // 3. Multisampled picture -> the one that's read back
        if (_msFramebuffer != 0)
        {
            GL.BindFramebuffer(GL.READ_FRAMEBUFFER, _msFramebuffer);
            GL.BindFramebuffer(GL.DRAW_FRAMEBUFFER, _resolveFramebuffer);
            GL.BlitFramebuffer(0, 0, _width, _height, 0, 0, _width, _height, GL.COLOR_BUFFER_BIT, GL.NEAREST);
        }
        GL.BindFramebuffer(GL.FRAMEBUFFER, 0);
        Check("drawing her");
    }

    /// <summary>
    /// Copies the picture into `pixels` (Width * Height * 4 bytes, premultiplied BGRA, top row first).
    /// With `wait` false it returns the previous frame's picture (one frame late, but the GPU and CPU don't wait
    /// on each other) and false on the first call after a resize.
    /// </summary>
    public bool Read(byte[] pixels, bool wait)
    {
        int bytes = _width * _height * 4;
        if (pixels.Length < bytes) throw new ArgumentException("pixel buffer too small", nameof(pixels));
        GL.BindFramebuffer(GL.READ_FRAMEBUFFER, _resolveFramebuffer);
        GL.PixelStorei(GL.PACK_ALIGNMENT, 4);
        bool got = false;
        if (wait)
        {
            fixed (byte* p = pixels) GL.ReadPixels(0, 0, _width, _height, GL.BGRA, GL.UNSIGNED_BYTE, p);
            got = true;
        }
        else
        {
            // Start reading this frame into one buffer, then copy out the other (last frame's)
            uint now = _readBuffers[_readIndex];
            GL.BindBuffer(GL.PIXEL_PACK_BUFFER, now);
            GL.ReadPixels(0, 0, _width, _height, GL.BGRA, GL.UNSIGNED_BYTE, null);
            if (_readPending)
            {
                uint last = _readBuffers[1 - _readIndex];
                GL.BindBuffer(GL.PIXEL_PACK_BUFFER, last);
                void* data = GL.MapBuffer(GL.PIXEL_PACK_BUFFER, GL.READ_ONLY);
                if (data != null)
                {
                    fixed (byte* p = pixels) Buffer.MemoryCopy(data, p, pixels.Length, bytes);
                    GL.UnmapBuffer(GL.PIXEL_PACK_BUFFER);
                    got = true;
                }
            }
            GL.BindBuffer(GL.PIXEL_PACK_BUFFER, 0);
            _readPending = true;
            _readIndex = 1 - _readIndex;
        }
        GL.BindFramebuffer(GL.READ_FRAMEBUFFER, 0);
        Check("reading her picture");
        return got;
    }

    public void Dispose()
    {
        DeleteTargets();
        uint x;
        foreach (uint t in _textures) { x = t; GL.DeleteTextures(1, &x); }
        foreach (uint b in new[] { _positionBuffer, _uvBuffer, _indexBuffer }) { x = b; if (x != 0) GL.DeleteBuffers(1, &x); }
        foreach (var p in new[] { _normal, _masked, _setupMask }) if (p is not null) GL.DeleteProgram(p.Id);
        if (_vertexArray != 0 && GL.DeleteVertexArrays != null) { x = _vertexArray; GL.DeleteVertexArrays(1, &x); _vertexArray = 0; }
        while (GL.GetError() != 0) { }
    }
}
