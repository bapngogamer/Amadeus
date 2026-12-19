using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AmadeusStandalone;

// ============================================================================
// Native Live2D, part 1 of 3: Live2D's Cubism Core and the parts of Live2D's framework
// her window needs, in C#.
//   - CubismCore: Live2DCubismCore.dll from the free Cubism SDK for Native, loaded at run time.
//   - Live2DModelFile: the .model3.json (which files make up her model).
//   - Live2DCoreModel: her model inside the Core (parameters, parts, meshes).
//   - Live2DPhysics, Live2DEyeBlink, Live2DBreath, Live2DLook: ported from Live2D's
//     Cubism Native Framework (Live2D Open Software License), same maths and timings.
//   - Live2DCharacter: puts it together each frame (pose, blink, look, breath, physics, mouth).
// Drawing: AmadeusLive2DRenderer.cs. Her window: AmadeusLive2D.cs. No WPF in this file.
// ============================================================================

[StructLayout(LayoutKind.Sequential)]
internal struct CsmVector2
{
    public float X;
    public float Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CsmVector4
{
    public float X;
    public float Y;
    public float Z;
    public float W;
}

/// <summary>
/// Live2D's Cubism Core (Live2DCubismCore.dll), loaded from a path once per run and kept loaded.
/// Works with the Core of SDK 4 and 5 (Core 6 has csmGetRenderOrders, older ones csmGetDrawableRenderOrders).
/// </summary>
internal static unsafe class CubismCore
{
    private static readonly object Gate = new();
    private static IntPtr _library;

    public static string LoadedPath { get; private set; } = "";
    public static string Version { get; private set; } = "";
    public static uint LatestMocVersion { get; private set; }

    // Last message the Core wrote (it explains, e.g., a damaged .moc3)
    private static volatile string _lastLog = "";
    public static string LastLog => _lastLog;

    // Drawable flags
    public const byte BlendAdditive = 1 << 0;
    public const byte BlendMultiplicative = 1 << 1;
    public const byte IsDoubleSided = 1 << 2;
    public const byte IsInvertedMask = 1 << 3;
    public const byte IsVisible = 1 << 0;
    public const byte VertexPositionsDidChange = 1 << 5;

    // Required
    public static delegate* unmanaged<uint> csmGetVersion;
    public static delegate* unmanaged<uint> csmGetLatestMocVersion;
    public static delegate* unmanaged<void*, uint, uint> csmGetMocVersion;
    public static delegate* unmanaged<void*, uint, IntPtr> csmReviveMocInPlace;
    public static delegate* unmanaged<IntPtr, uint> csmGetSizeofModel;
    public static delegate* unmanaged<IntPtr, void*, uint, IntPtr> csmInitializeModelInPlace;
    public static delegate* unmanaged<IntPtr, void> csmUpdateModel;
    public static delegate* unmanaged<IntPtr, CsmVector2*, CsmVector2*, float*, void> csmReadCanvasInfo;
    public static delegate* unmanaged<IntPtr, int> csmGetParameterCount;
    public static delegate* unmanaged<IntPtr, byte**> csmGetParameterIds;
    public static delegate* unmanaged<IntPtr, float*> csmGetParameterMinimumValues;
    public static delegate* unmanaged<IntPtr, float*> csmGetParameterMaximumValues;
    public static delegate* unmanaged<IntPtr, float*> csmGetParameterDefaultValues;
    public static delegate* unmanaged<IntPtr, float*> csmGetParameterValues;
    public static delegate* unmanaged<IntPtr, int> csmGetPartCount;
    public static delegate* unmanaged<IntPtr, byte**> csmGetPartIds;
    public static delegate* unmanaged<IntPtr, float*> csmGetPartOpacities;
    public static delegate* unmanaged<IntPtr, int> csmGetDrawableCount;
    public static delegate* unmanaged<IntPtr, byte**> csmGetDrawableIds;
    public static delegate* unmanaged<IntPtr, byte*> csmGetDrawableConstantFlags;
    public static delegate* unmanaged<IntPtr, byte*> csmGetDrawableDynamicFlags;
    public static delegate* unmanaged<IntPtr, int*> csmGetDrawableTextureIndices;
    public static delegate* unmanaged<IntPtr, float*> csmGetDrawableOpacities;
    public static delegate* unmanaged<IntPtr, int*> csmGetDrawableMaskCounts;
    public static delegate* unmanaged<IntPtr, int**> csmGetDrawableMasks;
    public static delegate* unmanaged<IntPtr, int*> csmGetDrawableVertexCounts;
    public static delegate* unmanaged<IntPtr, CsmVector2**> csmGetDrawableVertexPositions;
    public static delegate* unmanaged<IntPtr, CsmVector2**> csmGetDrawableVertexUvs;
    public static delegate* unmanaged<IntPtr, int*> csmGetDrawableIndexCounts;
    public static delegate* unmanaged<IntPtr, ushort**> csmGetDrawableIndices;
    public static delegate* unmanaged<IntPtr, void> csmResetDrawableDynamicFlags;

    // Optional (null when this Core doesn't have them)
    public static delegate* unmanaged<void*, uint, int> csmHasMocConsistency;
    public static delegate* unmanaged<IntPtr, int*> csmGetRenderOrders;   // Core 6 (SDK 5-r.5 and later)
    public static delegate* unmanaged<IntPtr, int*> csmGetDrawableRenderOrders;   // Older Cores
    public static delegate* unmanaged<IntPtr, int*> csmGetParameterRepeats;
    public static delegate* unmanaged<IntPtr, int*> csmGetDrawableBlendModes;
    public static delegate* unmanaged<IntPtr, CsmVector4*> csmGetDrawableMultiplyColors;
    public static delegate* unmanaged<IntPtr, CsmVector4*> csmGetDrawableScreenColors;
    public static delegate* unmanaged<IntPtr, int> csmGetOffscreenCount;
    public static delegate* unmanaged<delegate* unmanaged[Cdecl]<byte*, void>, void> csmSetLogFunction;

    public static bool IsLoaded => _library != IntPtr.Zero;

    /// <summary>Loads the Core from this file (once; later calls keep the first one). Throws with a readable message.</summary>
    public static void Load(string path)
    {
        lock (Gate)
        {
            if (_library != IntPtr.Zero) return;

            IntPtr library;
            try
            {
                library = NativeLibrary.Load(path);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                throw new InvalidOperationException(
                    $"could not load Live2D's Cubism Core ({path}): {ex.Message} " +
                    "(it must match this app: 64-bit Windows needs the windows\\x86_64 one).", ex);
            }

            var missing = new List<string>();
            IntPtr Need(string name)
            {
                if (NativeLibrary.TryGetExport(library, name, out var p)) return p;
                missing.Add(name);
                return IntPtr.Zero;
            }
            IntPtr Maybe(string name) => NativeLibrary.TryGetExport(library, name, out var p) ? p : IntPtr.Zero;

            csmGetVersion = (delegate* unmanaged<uint>)Need("csmGetVersion");
            csmGetLatestMocVersion = (delegate* unmanaged<uint>)Need("csmGetLatestMocVersion");
            csmGetMocVersion = (delegate* unmanaged<void*, uint, uint>)Need("csmGetMocVersion");
            csmReviveMocInPlace = (delegate* unmanaged<void*, uint, IntPtr>)Need("csmReviveMocInPlace");
            csmGetSizeofModel = (delegate* unmanaged<IntPtr, uint>)Need("csmGetSizeofModel");
            csmInitializeModelInPlace = (delegate* unmanaged<IntPtr, void*, uint, IntPtr>)Need("csmInitializeModelInPlace");
            csmUpdateModel = (delegate* unmanaged<IntPtr, void>)Need("csmUpdateModel");
            csmReadCanvasInfo = (delegate* unmanaged<IntPtr, CsmVector2*, CsmVector2*, float*, void>)Need("csmReadCanvasInfo");
            csmGetParameterCount = (delegate* unmanaged<IntPtr, int>)Need("csmGetParameterCount");
            csmGetParameterIds = (delegate* unmanaged<IntPtr, byte**>)Need("csmGetParameterIds");
            csmGetParameterMinimumValues = (delegate* unmanaged<IntPtr, float*>)Need("csmGetParameterMinimumValues");
            csmGetParameterMaximumValues = (delegate* unmanaged<IntPtr, float*>)Need("csmGetParameterMaximumValues");
            csmGetParameterDefaultValues = (delegate* unmanaged<IntPtr, float*>)Need("csmGetParameterDefaultValues");
            csmGetParameterValues = (delegate* unmanaged<IntPtr, float*>)Need("csmGetParameterValues");
            csmGetPartCount = (delegate* unmanaged<IntPtr, int>)Need("csmGetPartCount");
            csmGetPartIds = (delegate* unmanaged<IntPtr, byte**>)Need("csmGetPartIds");
            csmGetPartOpacities = (delegate* unmanaged<IntPtr, float*>)Need("csmGetPartOpacities");
            csmGetDrawableCount = (delegate* unmanaged<IntPtr, int>)Need("csmGetDrawableCount");
            csmGetDrawableIds = (delegate* unmanaged<IntPtr, byte**>)Need("csmGetDrawableIds");
            csmGetDrawableConstantFlags = (delegate* unmanaged<IntPtr, byte*>)Need("csmGetDrawableConstantFlags");
            csmGetDrawableDynamicFlags = (delegate* unmanaged<IntPtr, byte*>)Need("csmGetDrawableDynamicFlags");
            csmGetDrawableTextureIndices = (delegate* unmanaged<IntPtr, int*>)Need("csmGetDrawableTextureIndices");
            csmGetDrawableOpacities = (delegate* unmanaged<IntPtr, float*>)Need("csmGetDrawableOpacities");
            csmGetDrawableMaskCounts = (delegate* unmanaged<IntPtr, int*>)Need("csmGetDrawableMaskCounts");
            csmGetDrawableMasks = (delegate* unmanaged<IntPtr, int**>)Need("csmGetDrawableMasks");
            csmGetDrawableVertexCounts = (delegate* unmanaged<IntPtr, int*>)Need("csmGetDrawableVertexCounts");
            csmGetDrawableVertexPositions = (delegate* unmanaged<IntPtr, CsmVector2**>)Need("csmGetDrawableVertexPositions");
            csmGetDrawableVertexUvs = (delegate* unmanaged<IntPtr, CsmVector2**>)Need("csmGetDrawableVertexUvs");
            csmGetDrawableIndexCounts = (delegate* unmanaged<IntPtr, int*>)Need("csmGetDrawableIndexCounts");
            csmGetDrawableIndices = (delegate* unmanaged<IntPtr, ushort**>)Need("csmGetDrawableIndices");
            csmResetDrawableDynamicFlags = (delegate* unmanaged<IntPtr, void>)Need("csmResetDrawableDynamicFlags");

            csmHasMocConsistency = (delegate* unmanaged<void*, uint, int>)Maybe("csmHasMocConsistency");
            csmGetRenderOrders = (delegate* unmanaged<IntPtr, int*>)Maybe("csmGetRenderOrders");
            csmGetDrawableRenderOrders = (delegate* unmanaged<IntPtr, int*>)Maybe("csmGetDrawableRenderOrders");
            csmGetParameterRepeats = (delegate* unmanaged<IntPtr, int*>)Maybe("csmGetParameterRepeats");
            csmGetDrawableBlendModes = (delegate* unmanaged<IntPtr, int*>)Maybe("csmGetDrawableBlendModes");
            csmGetDrawableMultiplyColors = (delegate* unmanaged<IntPtr, CsmVector4*>)Maybe("csmGetDrawableMultiplyColors");
            csmGetDrawableScreenColors = (delegate* unmanaged<IntPtr, CsmVector4*>)Maybe("csmGetDrawableScreenColors");
            csmGetOffscreenCount = (delegate* unmanaged<IntPtr, int>)Maybe("csmGetOffscreenCount");
            csmSetLogFunction = (delegate* unmanaged<delegate* unmanaged[Cdecl]<byte*, void>, void>)Maybe("csmSetLogFunction");

            if (csmGetRenderOrders == null && csmGetDrawableRenderOrders == null)
                missing.Add("csmGetRenderOrders");
            if (missing.Count > 0)
            {
                NativeLibrary.Free(library);
                throw new InvalidOperationException(
                    $"{Path.GetFileName(path)} isn't a Cubism Core this app knows (missing {string.Join(", ", missing.Take(3))}).");
            }

            if (csmSetLogFunction != null) csmSetLogFunction(&OnCoreLog);

            uint v = csmGetVersion();
            Version = $"{v >> 24:D2}.{(v >> 16) & 0xFF:D2}.{v & 0xFFFF:D4}";
            LatestMocVersion = csmGetLatestMocVersion();
            LoadedPath = path;
            _library = library;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnCoreLog(byte* message)
    {
        try
        {
            if (message != null) _lastLog = Marshal.PtrToStringUTF8((IntPtr)message)?.Trim() ?? "";
        }
        catch
        {
            // Never let an exception cross back into the Core
        }
    }

    public static string[] Strings(byte** ids, int count)
    {
        var result = new string[count];
        for (int i = 0; i < count; i++)
            result[i] = Marshal.PtrToStringUTF8((IntPtr)ids[i]) ?? "";
        return result;
    }
}

/// <summary>A .model3.json: which files make up the model, and its EyeBlink / LipSync parameters.</summary>
internal sealed class Live2DModelFile
{
    public string Path { get; private init; } = "";
    public string Folder { get; private init; } = "";
    public string Moc { get; private init; } = "";
    public List<string> Textures { get; } = new();
    public string? Physics { get; private init; }
    public List<string> EyeBlinkIds { get; } = new();
    public List<string> LipSyncIds { get; } = new();
    public List<string> ExpressionNames { get; } = new();
    public List<string> MotionGroups { get; } = new();

    public static Live2DModelFile Load(string path)
    {
        string folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) ?? ".";
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var root = doc.RootElement;
        if (!root.TryGetProperty("FileReferences", out var refs) || refs.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("the .model3.json has no FileReferences.");

        string? Resolve(JsonElement e) =>
            e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString())
                ? System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, e.GetString()!.Replace('/', System.IO.Path.DirectorySeparatorChar)))
                : null;

        string moc = refs.TryGetProperty("Moc", out var m) ? Resolve(m) ?? "" : "";
        if (moc.Length == 0) throw new InvalidDataException("the .model3.json names no .moc3 file.");

        var file = new Live2DModelFile
        {
            Path = System.IO.Path.GetFullPath(path),
            Folder = folder,
            Moc = moc,
            Physics = refs.TryGetProperty("Physics", out var ph) ? Resolve(ph) : null
        };
        if (refs.TryGetProperty("Textures", out var textures) && textures.ValueKind == JsonValueKind.Array)
            foreach (var t in textures.EnumerateArray())
                if (Resolve(t) is { } texture) file.Textures.Add(texture);
        if (refs.TryGetProperty("Expressions", out var expressions) && expressions.ValueKind == JsonValueKind.Array)
            foreach (var x in expressions.EnumerateArray())
                if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty("Name", out var n) && n.GetString() is { Length: > 0 } name)
                    file.ExpressionNames.Add(name);
        if (refs.TryGetProperty("Motions", out var motions) && motions.ValueKind == JsonValueKind.Object)
            foreach (var group in motions.EnumerateObject()) file.MotionGroups.Add(group.Name);

        if (root.TryGetProperty("Groups", out var groups) && groups.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in groups.EnumerateArray())
            {
                if (g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("Ids", out var ids) || ids.ValueKind != JsonValueKind.Array) continue;
                string groupName = g.TryGetProperty("Name", out var gn) ? gn.GetString() ?? "" : "";
                var target = groupName.Equals("EyeBlink", StringComparison.OrdinalIgnoreCase) ? file.EyeBlinkIds
                    : groupName.Equals("LipSync", StringComparison.OrdinalIgnoreCase) ? file.LipSyncIds
                    : null;
                if (target is null) continue;
                foreach (var id in ids.EnumerateArray())
                    if (id.GetString() is { Length: > 0 } s) target.Add(s);
            }
        }
        if (file.Textures.Count == 0) throw new InvalidDataException("the .model3.json names no textures.");
        return file;
    }
}

/// <summary>Her model inside the Cubism Core: parameters, parts and meshes. One thread at a time.</summary>
internal sealed unsafe class Live2DCoreModel : IDisposable
{
    private void* _mocMemory;
    private void* _modelMemory;
    private float[] _saved = Array.Empty<float>();
    private readonly Dictionary<string, int> _parameterIndex = new(StringComparer.Ordinal);

    public IntPtr Handle { get; private set; }
    public uint MocVersion { get; private set; }

    public float CanvasWidth { get; private set; }    // Pixels
    public float CanvasHeight { get; private set; }
    public float OriginX { get; private set; }        // Pixels from the canvas's top left
    public float OriginY { get; private set; }
    public float PixelsPerUnit { get; private set; }

    public int ParameterCount { get; private set; }
    public string[] ParameterIds { get; private set; } = Array.Empty<string>();
    public float* Values { get; private set; }
    public float* Minimums { get; private set; }
    public float* Maximums { get; private set; }
    public float* Defaults { get; private set; }
    private int* _repeats;

    public int PartCount { get; private set; }
    public string[] PartIds { get; private set; } = Array.Empty<string>();
    public float* PartOpacities { get; private set; }

    public int DrawableCount { get; private set; }
    public string[] DrawableIds { get; private set; } = Array.Empty<string>();
    public byte* ConstantFlags { get; private set; }
    public byte* DynamicFlags { get; private set; }
    public int* TextureIndices { get; private set; }
    public float* Opacities { get; private set; }
    public int* MaskCounts { get; private set; }
    public int** Masks { get; private set; }
    public int* VertexCounts { get; private set; }
    public CsmVector2** VertexPositions { get; private set; }
    public CsmVector2** VertexUvs { get; private set; }
    public int* IndexCounts { get; private set; }
    public ushort** Indices { get; private set; }
    public int* BlendModes { get; private set; }               // null: older Core, use ConstantFlags
    public CsmVector4* MultiplyColors { get; private set; }    // null: older Core
    public CsmVector4* ScreenColors { get; private set; }
    public int OffscreenCount { get; private set; }

    public static Live2DCoreModel Load(string mocPath)
    {
        if (!CubismCore.IsLoaded) throw new InvalidOperationException("Live2D's Cubism Core isn't loaded.");
        byte[] bytes = File.ReadAllBytes(mocPath);
        var model = new Live2DCoreModel();
        try
        {
            model.Initialize(bytes, System.IO.Path.GetFileName(mocPath));
            return model;
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    private void Initialize(byte[] bytes, string name)
    {
        uint size = (uint)bytes.Length;
        _mocMemory = NativeMemory.AlignedAlloc((nuint)Math.Max(bytes.Length, 1), 64);   // csmAlignofMoc
        fixed (byte* source = bytes) Buffer.MemoryCopy(source, _mocMemory, bytes.Length, bytes.Length);

        MocVersion = CubismCore.csmGetMocVersion(_mocMemory, size);
        if (MocVersion == 0)
            throw new InvalidDataException($"{name} isn't a Live2D .moc3 file (or it's damaged).");
        if (MocVersion > CubismCore.LatestMocVersion)
            throw new InvalidDataException(
                $"{name} was made for a newer Live2D (moc version {MocVersion}) than this Cubism Core {CubismCore.Version} reads. A newer Cubism SDK for Native has a newer Core.");
        if (CubismCore.csmHasMocConsistency != null && CubismCore.csmHasMocConsistency(_mocMemory, size) == 0)
            throw new InvalidDataException($"{name} is damaged ({CubismCore.LastLog}).");

        IntPtr moc = CubismCore.csmReviveMocInPlace(_mocMemory, size);
        if (moc == IntPtr.Zero) throw new InvalidDataException($"the Cubism Core could not read {name} ({CubismCore.LastLog}).");

        uint modelSize = CubismCore.csmGetSizeofModel(moc);
        _modelMemory = NativeMemory.AlignedAlloc(modelSize, 16);   // csmAlignofModel
        Handle = CubismCore.csmInitializeModelInPlace(moc, _modelMemory, modelSize);
        if (Handle == IntPtr.Zero) throw new InvalidDataException($"the Cubism Core could not set up {name} ({CubismCore.LastLog}).");

        CsmVector2 canvasSize, origin;
        float ppu;
        CubismCore.csmReadCanvasInfo(Handle, &canvasSize, &origin, &ppu);
        CanvasWidth = canvasSize.X;
        CanvasHeight = canvasSize.Y;
        OriginX = origin.X;
        OriginY = origin.Y;
        PixelsPerUnit = ppu > 0 ? ppu : 1;

        ParameterCount = CubismCore.csmGetParameterCount(Handle);
        ParameterIds = CubismCore.Strings(CubismCore.csmGetParameterIds(Handle), ParameterCount);
        Values = CubismCore.csmGetParameterValues(Handle);
        Minimums = CubismCore.csmGetParameterMinimumValues(Handle);
        Maximums = CubismCore.csmGetParameterMaximumValues(Handle);
        Defaults = CubismCore.csmGetParameterDefaultValues(Handle);
        _repeats = CubismCore.csmGetParameterRepeats != null ? CubismCore.csmGetParameterRepeats(Handle) : null;
        for (int i = 0; i < ParameterCount; i++) _parameterIndex.TryAdd(ParameterIds[i], i);
        _saved = new float[ParameterCount];

        PartCount = CubismCore.csmGetPartCount(Handle);
        PartIds = CubismCore.Strings(CubismCore.csmGetPartIds(Handle), PartCount);
        PartOpacities = CubismCore.csmGetPartOpacities(Handle);

        DrawableCount = CubismCore.csmGetDrawableCount(Handle);
        DrawableIds = CubismCore.Strings(CubismCore.csmGetDrawableIds(Handle), DrawableCount);
        ConstantFlags = CubismCore.csmGetDrawableConstantFlags(Handle);
        DynamicFlags = CubismCore.csmGetDrawableDynamicFlags(Handle);
        TextureIndices = CubismCore.csmGetDrawableTextureIndices(Handle);
        Opacities = CubismCore.csmGetDrawableOpacities(Handle);
        MaskCounts = CubismCore.csmGetDrawableMaskCounts(Handle);
        Masks = CubismCore.csmGetDrawableMasks(Handle);
        VertexCounts = CubismCore.csmGetDrawableVertexCounts(Handle);
        VertexPositions = CubismCore.csmGetDrawableVertexPositions(Handle);
        VertexUvs = CubismCore.csmGetDrawableVertexUvs(Handle);
        IndexCounts = CubismCore.csmGetDrawableIndexCounts(Handle);
        Indices = CubismCore.csmGetDrawableIndices(Handle);
        BlendModes = CubismCore.csmGetDrawableBlendModes != null ? CubismCore.csmGetDrawableBlendModes(Handle) : null;
        MultiplyColors = CubismCore.csmGetDrawableMultiplyColors != null ? CubismCore.csmGetDrawableMultiplyColors(Handle) : null;
        ScreenColors = CubismCore.csmGetDrawableScreenColors != null ? CubismCore.csmGetDrawableScreenColors(Handle) : null;
        OffscreenCount = CubismCore.csmGetOffscreenCount != null ? CubismCore.csmGetOffscreenCount(Handle) : 0;

        SaveParameters();
    }

    /// <summary>Drawing order: RenderOrders[drawable] = its place (0 = drawn first).</summary>
    public int* RenderOrders =>
        CubismCore.csmGetRenderOrders != null ? CubismCore.csmGetRenderOrders(Handle) : CubismCore.csmGetDrawableRenderOrders(Handle);

    public int ParameterIndex(string id) => _parameterIndex.TryGetValue(id, out int i) ? i : -1;

    public float GetParameter(int index) => Values[index];

    /// <summary>Like CubismModel::SetParameterValue: kept in the parameter's range (or wrapped, for repeating ones).</summary>
    public void SetParameter(int index, float value, float weight = 1f)
    {
        if ((uint)index >= (uint)ParameterCount || float.IsNaN(value)) return;
        float min = Minimums[index], max = Maximums[index];
        if (_repeats != null && _repeats[index] != 0)
        {
            float range = max - min;
            if (value > max)
            {
                float over = ModF(value - max, range);
                value = float.IsNaN(over) ? max : min + over;
            }
            if (value < min)
            {
                float over = ModF(min - value, range);
                value = float.IsNaN(over) ? min : max - over;
            }
        }
        else
        {
            value = value < min ? min : value > max ? max : value;
        }
        Values[index] = weight == 1f ? value : Values[index] * (1f - weight) + value * weight;
    }

    public void AddParameter(int index, float value, float weight = 1f)
    {
        if ((uint)index < (uint)ParameterCount) SetParameter(index, Values[index] + value * weight);
    }

    public void MultiplyParameter(int index, float value, float weight = 1f)
    {
        if ((uint)index < (uint)ParameterCount) SetParameter(index, Values[index] * (1f + (value - 1f) * weight));
    }

    private static float ModF(float dividend, float divisor)
    {
        if (!float.IsFinite(dividend) || divisor == 0 || float.IsNaN(divisor)) return float.NaN;
        float a = MathF.Abs(dividend), b = MathF.Abs(divisor);
        return MathF.CopySign(a - MathF.Floor(a / b) * b, dividend);
    }

    public void SaveParameters()
    {
        for (int i = 0; i < ParameterCount; i++) _saved[i] = Values[i];
    }

    public void LoadParameters()
    {
        for (int i = 0; i < ParameterCount; i++) Values[i] = _saved[i];
    }

    /// <summary>Moves the meshes to the current parameters (csmUpdateModel).</summary>
    public void Update()
    {
        CubismCore.csmUpdateModel(Handle);
    }

    public void ResetDynamicFlags() => CubismCore.csmResetDrawableDynamicFlags(Handle);

    public bool IsDrawableVisible(int i) => (DynamicFlags[i] & CubismCore.IsVisible) != 0;

    public void Dispose()
    {
        Handle = IntPtr.Zero;
        if (_modelMemory != null) { NativeMemory.AlignedFree(_modelMemory); _modelMemory = null; }
        if (_mocMemory != null) { NativeMemory.AlignedFree(_mocMemory); _mocMemory = null; }
    }
}

/// <summary>Small maths from Live2D's CubismMath, kept identical (float).</summary>
internal static class Live2DMath
{
    public const float Pi = 3.1415926535897932384626433832795f;

    public static float DegreesToRadian(float degrees) => degrees / 180.0f * Pi;

    public static float DirectionToRadian(Vector2 from, Vector2 to)
    {
        float q1 = MathF.Atan2(to.Y, to.X);
        float q2 = MathF.Atan2(from.Y, from.X);
        float ret = q1 - q2;
        while (ret < -Pi) ret += Pi * 2.0f;
        while (ret > Pi) ret -= Pi * 2.0f;
        return ret;
    }

    public static Vector2 RadianToDirection(float totalAngle) => new(MathF.Sin(totalAngle), MathF.Cos(totalAngle));

    public static Vector2 Normalize(Vector2 v)
    {
        float length = MathF.Pow(v.X * v.X + v.Y * v.Y, 0.5f);
        return new Vector2(v.X / length, v.Y / length);
    }
}

/// <summary>
/// The model's physics (.physics3.json): hair, arms and so on swing from the parameters that drive them.
/// Port of CubismPhysics (Cubism Native Framework 5-r.5), including its quirks, so she moves as in Live2D's viewer.
/// </summary>
internal sealed unsafe class Live2DPhysics
{
    private const float AirResistance = 5.0f;
    private const float MaximumWeight = 100.0f;
    private const float MovementThreshold = 0.001f;
    private const float MaxDeltaTime = 5.0f;

    private enum Kind { X, Y, Angle }

    private struct Particle
    {
        public Vector2 InitialPosition;
        public float Mobility;
        public float Delay;
        public float Acceleration;
        public float Radius;
        public Vector2 Position;
        public Vector2 LastPosition;
        public Vector2 LastGravity;
        public Vector2 Force;
        public Vector2 Velocity;
    }

    private struct Normalization
    {
        public float Minimum;
        public float Maximum;
        public float Default;
    }

    private sealed class SubRig
    {
        public int InputCount, OutputCount, ParticleCount;
        public int BaseInputIndex, BaseOutputIndex, BaseParticleIndex;
        public Normalization NormalizationPosition, NormalizationAngle;
    }

    private sealed class Input
    {
        public string SourceId = "";
        public int SourceParameterIndex = -1;
        public float Weight;
        public Kind Type;
        public bool Reflect;
    }

    private sealed class Output
    {
        public string DestinationId = "";
        public int DestinationParameterIndex = -1;
        public int VertexIndex;
        public Vector2 TranslationScale = Vector2.Zero;   // Never read from the file by Live2D's framework either: X/Y outputs stay 0
        public float AngleScale;
        public float Weight;
        public Kind Type;
        public bool Reflect;
        public float ValueBelowMinimum;
        public float ValueExceededMaximum;
    }

    private readonly SubRig[] _settings;
    private readonly Input[] _inputs;
    private readonly Output[] _outputs;
    private readonly Particle[] _particles;
    private readonly float _fps;
    private readonly float[][] _currentRigOutputs;
    private readonly float[][] _previousRigOutputs;
    private float _currentRemainTime;
    private float[] _parameterCaches = Array.Empty<float>();
    private float[] _parameterInputCaches = Array.Empty<float>();
    private readonly Vector2 _gravity = new(0, -1);   // Options: Live2D's defaults
    private readonly Vector2 _wind = Vector2.Zero;

    public int SettingCount => _settings.Length;
    public IEnumerable<string> ParameterIds => _inputs.Select(i => i.SourceId).Concat(_outputs.Select(o => o.DestinationId)).Distinct();

    private Live2DPhysics(SubRig[] settings, Input[] inputs, Output[] outputs, Particle[] particles, float fps)
    {
        _settings = settings;
        _inputs = inputs;
        _outputs = outputs;
        _particles = particles;
        _fps = fps;
        _currentRigOutputs = settings.Select(s => new float[s.OutputCount]).ToArray();
        _previousRigOutputs = settings.Select(s => new float[s.OutputCount]).ToArray();
        Initialize();
    }

    public static Live2DPhysics Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var root = doc.RootElement;

        static float F(JsonElement e, params string[] path)
        {
            foreach (string p in path)
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return 0f;
            }
            return e.ValueKind == JsonValueKind.Number ? e.GetSingle() : 0f;
        }
        static bool B(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        static string S(JsonElement e, params string[] path)
        {
            foreach (string p in path)
            {
                if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return "";
            }
            return e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";
        }
        static Kind K(string type) => type == "Y" ? Kind.Y : type == "Angle" ? Kind.Angle : Kind.X;
        static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray()
                : Enumerable.Empty<JsonElement>();

        float fps = root.TryGetProperty("Meta", out var meta) ? F(meta, "Fps") : 0f;
        var settings = new List<SubRig>();
        var inputs = new List<Input>();
        var outputs = new List<Output>();
        var particles = new List<Particle>();

        foreach (var s in Items(root, "PhysicsSettings"))
        {
            var rig = new SubRig
            {
                NormalizationPosition = new Normalization
                {
                    Minimum = F(s, "Normalization", "Position", "Minimum"),
                    Maximum = F(s, "Normalization", "Position", "Maximum"),
                    Default = F(s, "Normalization", "Position", "Default")
                },
                NormalizationAngle = new Normalization
                {
                    Minimum = F(s, "Normalization", "Angle", "Minimum"),
                    Maximum = F(s, "Normalization", "Angle", "Maximum"),
                    Default = F(s, "Normalization", "Angle", "Default")
                },
                BaseInputIndex = inputs.Count,
                BaseOutputIndex = outputs.Count,
                BaseParticleIndex = particles.Count
            };
            foreach (var i in Items(s, "Input"))
            {
                inputs.Add(new Input
                {
                    SourceId = S(i, "Source", "Id"),
                    Weight = F(i, "Weight"),
                    Type = K(S(i, "Type")),
                    Reflect = B(i, "Reflect")
                });
            }
            foreach (var o in Items(s, "Output"))
            {
                outputs.Add(new Output
                {
                    DestinationId = S(o, "Destination", "Id"),
                    VertexIndex = (int)F(o, "VertexIndex"),
                    AngleScale = F(o, "Scale"),
                    Weight = F(o, "Weight"),
                    Type = K(S(o, "Type")),
                    Reflect = B(o, "Reflect")
                });
            }
            foreach (var v in Items(s, "Vertices"))
            {
                particles.Add(new Particle
                {
                    Mobility = F(v, "Mobility"),
                    Delay = F(v, "Delay"),
                    Acceleration = F(v, "Acceleration"),
                    Radius = F(v, "Radius"),
                    Position = new Vector2(F(v, "Position", "X"), F(v, "Position", "Y"))
                });
            }
            rig.InputCount = inputs.Count - rig.BaseInputIndex;
            rig.OutputCount = outputs.Count - rig.BaseOutputIndex;
            rig.ParticleCount = particles.Count - rig.BaseParticleIndex;
            settings.Add(rig);
        }
        return new Live2DPhysics(settings.ToArray(), inputs.ToArray(), outputs.ToArray(), particles.ToArray(), fps);
    }

    private void Initialize()
    {
        foreach (var rig in _settings)
        {
            if (rig.ParticleCount == 0) continue;
            int b = rig.BaseParticleIndex;
            ref var top = ref _particles[b];
            top.InitialPosition = Vector2.Zero;
            top.LastPosition = top.InitialPosition;
            top.LastGravity = new Vector2(0, 1);
            top.Velocity = Vector2.Zero;
            top.Force = Vector2.Zero;
            for (int i = 1; i < rig.ParticleCount; i++)
            {
                ref var p = ref _particles[b + i];
                p.InitialPosition = _particles[b + i - 1].InitialPosition + new Vector2(0, p.Radius);
                p.Position = p.InitialPosition;
                p.LastPosition = p.InitialPosition;
                p.LastGravity = new Vector2(0, 1);
                p.Velocity = Vector2.Zero;
                p.Force = Vector2.Zero;
            }
        }
    }

    private static int Sign(float value) => value > 0f ? 1 : value < 0f ? -1 : 0;

    private static float NormalizeParameterValue(float value, float parameterMinimum, float parameterMaximum,
        float normalizedMinimum, float normalizedMaximum, float normalizedDefault, bool isInverted)
    {
        float result = 0f;
        float maxValue = MathF.Max(parameterMaximum, parameterMinimum);
        if (maxValue < value) value = maxValue;
        float minValue = MathF.Min(parameterMaximum, parameterMinimum);
        if (minValue > value) value = minValue;

        float minNormValue = MathF.Min(normalizedMinimum, normalizedMaximum);
        float maxNormValue = MathF.Max(normalizedMinimum, normalizedMaximum);
        float middleNormValue = normalizedDefault;
        float middleValue = minValue + MathF.Abs(maxValue - minValue) / 2.0f;
        float paramValue = value - middleValue;

        switch (Sign(paramValue))
        {
            case 1:
            {
                float nLength = maxNormValue - middleNormValue;
                float pLength = maxValue - middleValue;
                if (pLength != 0f) result = paramValue * (nLength / pLength) + middleNormValue;
                break;
            }
            case -1:
            {
                float nLength = minNormValue - middleNormValue;
                float pLength = minValue - middleValue;
                if (pLength != 0f) result = paramValue * (nLength / pLength) + middleNormValue;
                break;
            }
            default:
                result = middleNormValue;
                break;
        }
        return isInverted ? result : result * -1.0f;
    }

    private void LoadInputs(SubRig rig, float* values, float* minimums, float* maximums, float[]? caches,
                            Live2DCoreModel model, out Vector2 totalTranslation, out float totalAngle)
    {
        totalTranslation = Vector2.Zero;
        totalAngle = 0f;
        for (int i = 0; i < rig.InputCount; i++)
        {
            var input = _inputs[rig.BaseInputIndex + i];
            float weight = input.Weight / MaximumWeight;
            if (input.SourceParameterIndex == -1) input.SourceParameterIndex = model.ParameterIndex(input.SourceId);
            int p = input.SourceParameterIndex;
            if (p < 0) continue;   // Not in this model
            float value = caches is null ? values[p] : caches[p];
            switch (input.Type)
            {
                case Kind.X:
                    totalTranslation.X += NormalizeParameterValue(value, minimums[p], maximums[p],
                        rig.NormalizationPosition.Minimum, rig.NormalizationPosition.Maximum, rig.NormalizationPosition.Default,
                        input.Reflect) * weight;
                    break;
                case Kind.Y:
                    totalTranslation.Y += NormalizeParameterValue(value, minimums[p], maximums[p],
                        rig.NormalizationPosition.Minimum, rig.NormalizationPosition.Maximum, rig.NormalizationPosition.Default,
                        input.Reflect) * weight;
                    break;
                default:
                    totalAngle += NormalizeParameterValue(value, minimums[p], maximums[p],
                        rig.NormalizationAngle.Minimum, rig.NormalizationAngle.Maximum, rig.NormalizationAngle.Default,
                        input.Reflect) * weight;
                    break;
            }
        }

        float radAngle = Live2DMath.DegreesToRadian(-totalAngle);
        totalTranslation.X = totalTranslation.X * MathF.Cos(radAngle) - totalTranslation.Y * MathF.Sin(radAngle);
        totalTranslation.Y = totalTranslation.X * MathF.Sin(radAngle) + totalTranslation.Y * MathF.Cos(radAngle);   // New X, as in Live2D's code
    }

    private float OutputValue(Output output, int baseParticle, int particleIndex)
    {
        Vector2 translation = _particles[baseParticle + particleIndex].Position - _particles[baseParticle + particleIndex - 1].Position;
        float value;
        switch (output.Type)
        {
            case Kind.X:
                value = translation.X;
                break;
            case Kind.Y:
                value = translation.Y;
                break;
            default:
            {
                Vector2 parentGravity = particleIndex >= 2
                    ? _particles[baseParticle + particleIndex - 1].Position - _particles[baseParticle + particleIndex - 2].Position
                    : _gravity * -1.0f;
                value = Live2DMath.DirectionToRadian(parentGravity, translation);
                break;
            }
        }
        return output.Reflect ? -value : value;
    }

    private static void UpdateOutputParameterValue(ref float parameterValue, float minimum, float maximum, float translation, Output output)
    {
        float outputScale = output.Type switch
        {
            Kind.X => output.TranslationScale.X,
            Kind.Y => output.TranslationScale.Y,
            _ => output.AngleScale
        };
        float value = translation * outputScale;
        if (value < minimum)
        {
            if (value < output.ValueBelowMinimum) output.ValueBelowMinimum = value;
            value = minimum;
        }
        else if (value > maximum)
        {
            if (value > output.ValueExceededMaximum) output.ValueExceededMaximum = value;
            value = maximum;
        }

        float weight = output.Weight / MaximumWeight;
        parameterValue = weight >= 1f ? value : parameterValue * (1f - weight) + value * weight;
    }

    private void UpdateParticles(int b, int count, Vector2 totalTranslation, float totalAngle, float threshold, float deltaTimeSeconds)
    {
        _particles[b].Position = totalTranslation;
        Vector2 currentGravity = Live2DMath.Normalize(Live2DMath.RadianToDirection(Live2DMath.DegreesToRadian(totalAngle)));

        for (int i = 1; i < count; i++)
        {
            ref var s = ref _particles[b + i];
            ref var prev = ref _particles[b + i - 1];

            s.Force = currentGravity * s.Acceleration + _wind;
            s.LastPosition = s.Position;
            float delay = s.Delay * deltaTimeSeconds * 30.0f;

            Vector2 direction = new(s.Position.X - prev.Position.X, s.Position.Y - prev.Position.Y);
            float radian = Live2DMath.DirectionToRadian(s.LastGravity, currentGravity) / AirResistance;
            direction.X = MathF.Cos(radian) * direction.X - direction.Y * MathF.Sin(radian);
            direction.Y = MathF.Sin(radian) * direction.X + direction.Y * MathF.Cos(radian);   // New X, as in Live2D's code

            s.Position = prev.Position + direction;
            Vector2 velocity = s.Velocity * delay;
            Vector2 force = s.Force * delay * delay;
            s.Position = s.Position + velocity + force;

            Vector2 newDirection = Live2DMath.Normalize(s.Position - prev.Position);
            s.Position = prev.Position + newDirection * s.Radius;
            if (MathF.Abs(s.Position.X) < threshold) s.Position.X = 0f;

            if (delay != 0f)
            {
                s.Velocity = new Vector2(s.Position.X - s.LastPosition.X, s.Position.Y - s.LastPosition.Y);
                s.Velocity /= delay;
                s.Velocity *= s.Mobility;
            }
            s.Force = Vector2.Zero;
            s.LastGravity = currentGravity;
        }
    }

    private void UpdateParticlesForStabilization(int b, int count, Vector2 totalTranslation, float totalAngle, float threshold)
    {
        _particles[b].Position = totalTranslation;
        Vector2 currentGravity = Live2DMath.Normalize(Live2DMath.RadianToDirection(Live2DMath.DegreesToRadian(totalAngle)));

        for (int i = 1; i < count; i++)
        {
            ref var s = ref _particles[b + i];
            s.Force = currentGravity * s.Acceleration + _wind;
            s.LastPosition = s.Position;
            s.Velocity = Vector2.Zero;
            Vector2 force = Live2DMath.Normalize(s.Force) * s.Radius;
            s.Position = _particles[b + i - 1].Position + force;
            if (MathF.Abs(s.Position.X) < threshold) s.Position.X = 0f;
            s.Force = Vector2.Zero;
            s.LastGravity = currentGravity;
        }
    }

    private void EnsureCaches(Live2DCoreModel model, bool fillInputs)
    {
        int count = model.ParameterCount;
        if (_parameterCaches.Length < count) Array.Resize(ref _parameterCaches, count);
        if (_parameterInputCaches.Length < count)
        {
            _parameterInputCaches = new float[count];
            if (fillInputs)
                for (int j = 0; j < count; j++) _parameterInputCaches[j] = model.Values[j];
        }
    }

    /// <summary>Settles everything where the current parameters would leave it (no swinging in).</summary>
    public void Stabilization(Live2DCoreModel model)
    {
        float* values = model.Values, minimums = model.Minimums, maximums = model.Maximums;
        EnsureCaches(model, false);
        for (int j = 0; j < model.ParameterCount; j++)
        {
            _parameterCaches[j] = values[j];
            _parameterInputCaches[j] = values[j];
        }

        for (int r = 0; r < _settings.Length; r++)
        {
            var rig = _settings[r];
            LoadInputs(rig, values, minimums, maximums, null, model, out var totalTranslation, out float totalAngle);
            UpdateParticlesForStabilization(rig.BaseParticleIndex, rig.ParticleCount, totalTranslation, totalAngle,
                MovementThreshold * rig.NormalizationPosition.Maximum);

            for (int i = 0; i < rig.OutputCount; i++)
            {
                var output = _outputs[rig.BaseOutputIndex + i];
                int particleIndex = output.VertexIndex;
                if (output.DestinationParameterIndex == -1) output.DestinationParameterIndex = model.ParameterIndex(output.DestinationId);
                int d = output.DestinationParameterIndex;
                if (d < 0 || particleIndex < 1 || particleIndex >= rig.ParticleCount) continue;

                float outputValue = OutputValue(output, rig.BaseParticleIndex, particleIndex);
                _currentRigOutputs[r][i] = outputValue;
                _previousRigOutputs[r][i] = outputValue;
                UpdateOutputParameterValue(ref values[d], minimums[d], maximums[d], outputValue, output);
                _parameterCaches[d] = values[d];
            }
        }
    }

    /// <summary>One frame of physics (CubismPhysics::Evaluate).</summary>
    public void Evaluate(Live2DCoreModel model, float deltaTimeSeconds)
    {
        if (deltaTimeSeconds <= 0f) return;

        _currentRemainTime += deltaTimeSeconds;
        if (_currentRemainTime > MaxDeltaTime) _currentRemainTime = 0f;

        float* values = model.Values, minimums = model.Minimums, maximums = model.Maximums;
        EnsureCaches(model, true);
        float physicsDeltaTime = _fps > 0f ? 1.0f / _fps : deltaTimeSeconds;

        while (_currentRemainTime >= physicsDeltaTime)
        {
            for (int r = 0; r < _settings.Length; r++)
                Array.Copy(_currentRigOutputs[r], _previousRigOutputs[r], _currentRigOutputs[r].Length);

            // Inputs at the moment of this physics step: between the last inputs and the current parameters
            float inputWeight = physicsDeltaTime / _currentRemainTime;
            for (int j = 0; j < model.ParameterCount; j++)
            {
                _parameterCaches[j] = _parameterInputCaches[j] * (1.0f - inputWeight) + values[j] * inputWeight;
                _parameterInputCaches[j] = _parameterCaches[j];
            }

            for (int r = 0; r < _settings.Length; r++)
            {
                var rig = _settings[r];
                LoadInputs(rig, values, minimums, maximums, _parameterCaches, model, out var totalTranslation, out float totalAngle);
                UpdateParticles(rig.BaseParticleIndex, rig.ParticleCount, totalTranslation, totalAngle,
                    MovementThreshold * rig.NormalizationPosition.Maximum, physicsDeltaTime);

                for (int i = 0; i < rig.OutputCount; i++)
                {
                    var output = _outputs[rig.BaseOutputIndex + i];
                    int particleIndex = output.VertexIndex;
                    if (output.DestinationParameterIndex == -1) output.DestinationParameterIndex = model.ParameterIndex(output.DestinationId);
                    int d = output.DestinationParameterIndex;
                    if (d < 0 || particleIndex < 1 || particleIndex >= rig.ParticleCount) continue;

                    float outputValue = OutputValue(output, rig.BaseParticleIndex, particleIndex);
                    _currentRigOutputs[r][i] = outputValue;
                    UpdateOutputParameterValue(ref _parameterCaches[d], minimums[d], maximums[d], outputValue, output);
                }
            }
            _currentRemainTime -= physicsDeltaTime;
        }

        Interpolate(model, _currentRemainTime / physicsDeltaTime);
    }

    private void Interpolate(Live2DCoreModel model, float weight)
    {
        float* values = model.Values, minimums = model.Minimums, maximums = model.Maximums;
        for (int r = 0; r < _settings.Length; r++)
        {
            var rig = _settings[r];
            for (int i = 0; i < rig.OutputCount; i++)
            {
                var output = _outputs[rig.BaseOutputIndex + i];
                int d = output.DestinationParameterIndex;
                if (d < 0) continue;
                UpdateOutputParameterValue(ref values[d], minimums[d], maximums[d],
                    _previousRigOutputs[r][i] * (1 - weight) + _currentRigOutputs[r][i] * weight, output);
            }
        }
    }
}

/// <summary>Blinking (CubismEyeBlink): every few seconds at random, 0.1 s closing, 0.05 s shut, 0.15 s opening.</summary>
internal sealed class Live2DEyeBlink
{
    private enum State { First, Interval, Closing, Closed, Opening }

    private readonly int[] _parameters;
    private readonly Random _random = new();
    private State _state = State.First;
    private float _nextBlinkingTime;
    private float _stateStartTimeSeconds;
    private float _userTimeSeconds;

    public float BlinkingIntervalSeconds { get; set; } = 4.0f;
    public float ClosingSeconds { get; set; } = 0.1f;
    public float ClosedSeconds { get; set; } = 0.05f;
    public float OpeningSeconds { get; set; } = 0.15f;

    public Live2DEyeBlink(int[] parameters) => _parameters = parameters;

    private float NextBlinkingTiming() => _userTimeSeconds + _random.NextSingle() * (2.0f * BlinkingIntervalSeconds - 1.0f);

    public void Update(Live2DCoreModel model, float deltaTimeSeconds)
    {
        _userTimeSeconds += deltaTimeSeconds;
        float value;
        float t;
        switch (_state)
        {
            case State.Closing:
                t = (_userTimeSeconds - _stateStartTimeSeconds) / ClosingSeconds;
                if (t >= 1.0f)
                {
                    t = 1.0f;
                    _state = State.Closed;
                    _stateStartTimeSeconds = _userTimeSeconds;
                }
                value = 1.0f - t;
                break;
            case State.Closed:
                t = (_userTimeSeconds - _stateStartTimeSeconds) / ClosedSeconds;
                if (t >= 1.0f)
                {
                    _state = State.Opening;
                    _stateStartTimeSeconds = _userTimeSeconds;
                }
                value = 0.0f;
                break;
            case State.Opening:
                t = (_userTimeSeconds - _stateStartTimeSeconds) / OpeningSeconds;
                if (t >= 1.0f)
                {
                    t = 1.0f;
                    _state = State.Interval;
                    _nextBlinkingTime = NextBlinkingTiming();
                }
                value = t;
                break;
            case State.Interval:
                if (_nextBlinkingTime < _userTimeSeconds)
                {
                    _state = State.Closing;
                    _stateStartTimeSeconds = _userTimeSeconds;
                }
                value = 1.0f;
                break;
            default:
                _state = State.Interval;
                _nextBlinkingTime = NextBlinkingTiming();
                value = 1.0f;
                break;
        }
        foreach (int p in _parameters) model.SetParameter(p, value);
    }
}

/// <summary>Breathing (CubismBreath): slow sine waves added to some parameters.</summary>
internal sealed class Live2DBreath
{
    private readonly record struct Wave(int Parameter, float Offset, float Peak, float Cycle, float Weight);

    private readonly List<Wave> _waves = new();
    private float _currentTime;

    public int Count => _waves.Count;

    public void Add(int parameter, float offset, float peak, float cycle, float weight)
    {
        if (parameter >= 0) _waves.Add(new Wave(parameter, offset, peak, cycle, weight));
    }

    public void Update(Live2DCoreModel model, float deltaTimeSeconds)
    {
        _currentTime += deltaTimeSeconds;
        float t = _currentTime * 2.0f * Live2DMath.Pi;
        foreach (var w in _waves)
            model.AddParameter(w.Parameter, w.Offset + w.Peak * MathF.Sin(t / w.Cycle), w.Weight);
    }
}

/// <summary>Where she looks (CubismTargetPoint): turns toward the target with a natural speed-up and slow-down.</summary>
internal sealed class Live2DLook
{
    private const int FrameRate = 30;
    private const float Epsilon = 0.01f;

    private float _faceTargetX, _faceTargetY, _faceX, _faceY, _faceVX, _faceVY;
    private float _lastTimeSeconds, _userTimeSeconds;

    public float X => _faceX;
    public float Y => _faceY;

    public void Set(float x, float y)
    {
        _faceTargetX = x;
        _faceTargetY = y;
    }

    public void Update(float deltaTimeSeconds)
    {
        _userTimeSeconds += deltaTimeSeconds;
        const float FaceParamMaxV = 40.0f / 10.0f;
        const float MaxV = FaceParamMaxV * 1.0f / FrameRate;

        if (_lastTimeSeconds == 0.0f)
        {
            _lastTimeSeconds = _userTimeSeconds;
            return;
        }

        float deltaTimeWeight = (_userTimeSeconds - _lastTimeSeconds) * FrameRate;
        _lastTimeSeconds = _userTimeSeconds;

        const float TimeToMaxSpeed = 0.15f;
        const float FrameToMaxSpeed = TimeToMaxSpeed * FrameRate;
        float maxA = deltaTimeWeight * MaxV / FrameToMaxSpeed;

        float dx = _faceTargetX - _faceX;
        float dy = _faceTargetY - _faceY;
        if (MathF.Abs(dx) <= Epsilon && MathF.Abs(dy) <= Epsilon) return;

        float d = MathF.Sqrt(dx * dx + dy * dy);
        float vx = MaxV * dx / d;
        float vy = MaxV * dy / d;
        float ax = vx - _faceVX;
        float ay = vy - _faceVY;
        float a = MathF.Sqrt(ax * ax + ay * ay);
        if (a < -maxA || a > maxA)
        {
            ax *= maxA / a;
            ay *= maxA / a;
        }
        _faceVX += ax;
        _faceVY += ay;

        {
            float maxV = 0.5f * (MathF.Sqrt(maxA * maxA + 16.0f * maxA * d - 8.0f * maxA * d) - maxA);
            float curV = MathF.Sqrt(_faceVX * _faceVX + _faceVY * _faceVY);
            if (curV > maxV)
            {
                _faceVX *= maxV / curV;
                _faceVY *= maxV / curV;
            }
        }
        _faceX += _faceVX;
        _faceY += _faceVY;
    }
}

/// <summary>
/// Her model, alive: loads the model3.json with the Core, and each frame sets her pose (emotion), blinks, looks,
/// breathes, runs physics and opens her mouth, in the same order as Live2D's own sample app.
/// One thread only (her render thread).
/// </summary>
internal sealed unsafe class Live2DCharacter : IDisposable
{
    // Room around her, as shares of her model's size (her picture's shape uses the same numbers)
    public const double SideRoom = 1.04;   // Width: 4% more than her model
    public const double HeadRoom = 0.03;   // Above her head: 3% of her model's height

    private readonly int[] _eyeBlinkParameters;
    private readonly int[] _mouthParameters;
    private readonly HashSet<string> _eyeBlinkIds;
    private readonly Live2DEyeBlink? _eyeBlink;
    private readonly Live2DBreath _breath = new();
    private readonly Live2DLook _look = new();
    private readonly Live2DPhysics? _physics;
    private readonly int _eyeBallX, _eyeBallY, _angleX, _angleY, _angleZ, _bodyAngleX;

    // Pose: parameter index -> value it eases to, and the value it holds now
    private Dictionary<int, float> _targets = new();
    private readonly Dictionary<int, float> _current = new();
    private float _eyeTarget = 1f, _eyeScale = 1f;
    private float _mouthTarget, _mouth;

    public Live2DModelFile File { get; }
    public Live2DCoreModel Model { get; }
    public bool HasPhysics => _physics is not null;
    public IReadOnlyCollection<string> EyeBlinkIds => _eyeBlinkIds;
    public IReadOnlyList<string> MouthIds { get; }

    // Her model standing still (hidden meshes and full-canvas sheets left out), in canvas pixels (y down)
    public double BoundsX { get; private set; }
    public double BoundsY { get; private set; }
    public double BoundsWidth { get; private set; }
    public double BoundsHeight { get; private set; }

    private Live2DCharacter(Live2DModelFile file, Live2DCoreModel model, Live2DPhysics? physics)
    {
        File = file;
        Model = model;
        _physics = physics;

        var blinkIds = file.EyeBlinkIds.Where(id => model.ParameterIndex(id) >= 0).Distinct().ToList();
        _eyeBlinkIds = new HashSet<string>(blinkIds, StringComparer.Ordinal);
        _eyeBlinkParameters = blinkIds.Select(model.ParameterIndex).ToArray();
        if (_eyeBlinkParameters.Length > 0) _eyeBlink = new Live2DEyeBlink(_eyeBlinkParameters);

        // Lip sync: the model's LipSync group, else the standard mouth parameter (her model's group is empty)
        var mouthIds = file.LipSyncIds.Where(id => model.ParameterIndex(id) >= 0).Distinct().ToList();
        if (mouthIds.Count == 0 && model.ParameterIndex("ParamMouthOpenY") >= 0) mouthIds.Add("ParamMouthOpenY");
        MouthIds = mouthIds;
        _mouthParameters = mouthIds.Select(model.ParameterIndex).ToArray();

        _eyeBallX = model.ParameterIndex("ParamEyeBallX");
        _eyeBallY = model.ParameterIndex("ParamEyeBallY");
        _angleX = model.ParameterIndex("ParamAngleX");
        _angleY = model.ParameterIndex("ParamAngleY");
        _angleZ = model.ParameterIndex("ParamAngleZ");
        _bodyAngleX = model.ParameterIndex("ParamBodyAngleX");

        // Live2D's sample app breathing (only the parameters the model has)
        _breath.Add(_angleX, 0.0f, 15.0f, 6.5345f, 0.5f);
        _breath.Add(_angleY, 0.0f, 8.0f, 3.5345f, 0.5f);
        _breath.Add(_angleZ, 0.0f, 10.0f, 5.5345f, 0.5f);
        _breath.Add(_bodyAngleX, 0.0f, 4.0f, 15.5345f, 0.5f);
        _breath.Add(model.ParameterIndex("ParamBreath"), 0.5f, 0.5f, 3.2345f, 0.5f);
    }

    /// <summary>Loads a .model3.json (the Core must be loaded). Throws with a readable message.</summary>
    public static Live2DCharacter Load(string model3Path)
    {
        var file = Live2DModelFile.Load(model3Path);
        if (!System.IO.File.Exists(file.Moc)) throw new FileNotFoundException($"her model's {System.IO.Path.GetFileName(file.Moc)} is missing.");
        foreach (string texture in file.Textures)
            if (!System.IO.File.Exists(texture)) throw new FileNotFoundException($"her model's texture {System.IO.Path.GetFileName(texture)} is missing.");

        var model = Live2DCoreModel.Load(file.Moc);
        try
        {
            Live2DPhysics? physics = file.Physics is { } p && System.IO.File.Exists(p) ? Live2DPhysics.Load(p) : null;
            var character = new Live2DCharacter(file, model, physics);
            character.Measure();
            physics?.Stabilization(model);
            model.SaveParameters();
            model.Update();
            return character;
        }
        catch
        {
            model.Dispose();
            throw;
        }
    }

    // Where she is drawn standing still. Sheets as big as the whole canvas are left out: her model has an invisible
    // "Paper" sheet that would make her look small.
    private void Measure()
    {
        var m = Model;
        m.Update();
        float ppu = m.PixelsPerUnit;
        float canvasW = m.CanvasWidth / ppu, canvasH = m.CanvasHeight / ppu;   // Model units
        float x1 = float.MaxValue, y1 = float.MaxValue, x2 = float.MinValue, y2 = float.MinValue;
        for (int i = 0; i < m.DrawableCount; i++)
        {
            if (!m.IsDrawableVisible(i) || m.Opacities[i] < 0.05f) continue;
            int n = m.VertexCounts[i];
            CsmVector2* v = m.VertexPositions[i];
            float a1 = float.MaxValue, b1 = float.MaxValue, a2 = float.MinValue, b2 = float.MinValue;
            for (int j = 0; j < n; j++)
            {
                a1 = MathF.Min(a1, v[j].X);
                a2 = MathF.Max(a2, v[j].X);
                b1 = MathF.Min(b1, v[j].Y);
                b2 = MathF.Max(b2, v[j].Y);
            }
            if (n == 0 || (a2 - a1 >= canvasW * 0.95f && b2 - b1 >= canvasH * 0.95f)) continue;
            x1 = MathF.Min(x1, a1);
            x2 = MathF.Max(x2, a2);
            y1 = MathF.Min(y1, b1);
            y2 = MathF.Max(y2, b2);
        }
        if (!(x2 > x1 && y2 > y1))   // Nothing measurable: the whole canvas
        {
            BoundsX = 0;
            BoundsY = 0;
            BoundsWidth = m.CanvasWidth;
            BoundsHeight = m.CanvasHeight;
            return;
        }
        // Model units (y up) -> canvas pixels (y down)
        BoundsX = x1 * ppu + m.OriginX;
        BoundsY = m.OriginY - y2 * ppu;
        BoundsWidth = (x2 - x1) * ppu;
        BoundsHeight = (y2 - y1) * ppu;
    }

    /// <summary>Her picture's shape (width / height) when this much of her shows from the top (1 = all).</summary>
    public double AspectFor(double view) =>
        BoundsWidth > 0 && BoundsHeight > 0 ? BoundsWidth * SideRoom / (BoundsHeight * (Math.Clamp(view, 0.1, 1) + HeadRoom)) : 0;

    /// <summary>Pose IDs this model doesn't have.</summary>
    public IEnumerable<string> MissingIds(IEnumerable<string> ids) =>
        ids.Where(id => !_eyeBlinkIds.Contains(id) && Model.ParameterIndex(id) < 0).Distinct();

    /// <summary>
    /// Her pose: parameters ease to these values; ones the last pose moved and this one doesn't go back to default.
    /// Eye-blink parameters scale her blinking eyes (0 = shut, 1 = open).
    /// </summary>
    public void SetPose(IReadOnlyDictionary<string, double>? pose)
    {
        var next = new Dictionary<int, float>();
        float eyes = 1f;
        if (pose is not null)
        {
            foreach (var (id, raw) in pose)
            {
                if (!double.IsFinite(raw)) continue;
                float value = (float)raw;
                if (_eyeBlinkIds.Contains(id))
                {
                    eyes = Math.Clamp(value, 0f, 1f);
                    continue;
                }
                int index = Model.ParameterIndex(id);
                if (index < 0) continue;   // Not in this model
                next[index] = Math.Clamp(value, Model.Minimums[index], Model.Maximums[index]);
            }
        }
        foreach (int index in _current.Keys)
            if (!next.ContainsKey(index)) next[index] = Model.Defaults[index];
        _targets = next;
        _eyeTarget = eyes;
    }

    /// <summary>How far her mouth is open, 0 to 1 (eased).</summary>
    public void SetMouth(float value) => _mouthTarget = Math.Clamp(value, 0f, 1f);

    /// <summary>Where she looks, -1 to 1 each way (eased).</summary>
    public void SetLook(float x, float y) => _look.Set(Math.Clamp(x, -1f, 1f), Math.Clamp(y, -1f, 1f));

    /// <summary>One frame.</summary>
    public void Update(float deltaTimeSeconds)
    {
        float dt = Math.Clamp(deltaTimeSeconds, 0f, 0.1f);
        var m = Model;

        m.LoadParameters();   // Last frame's base values (her pose)

        // Her pose eases in (settles in about half a second). Saved, so physics and the next frame start from it.
        float k = 1f - MathF.Exp(-dt * 7f);
        List<int>? done = null;
        foreach (var (index, target) in _targets)
        {
            float value = _current.TryGetValue(index, out float c) ? c : m.Values[index];
            value += (target - value) * k;
            if (MathF.Abs(target - value) < 0.002f) value = target;
            m.SetParameter(index, value);
            if (value == target && target == m.Defaults[index])   // Back to normal: stop holding it
            {
                _current.Remove(index);
                (done ??= new List<int>()).Add(index);
            }
            else
            {
                _current[index] = value;
            }
        }
        if (done is not null)
            foreach (int index in done) _targets.Remove(index);
        _eyeScale += (_eyeTarget - _eyeScale) * k;
        if (MathF.Abs(_eyeTarget - _eyeScale) < 0.002f) _eyeScale = _eyeTarget;

        m.SaveParameters();

        // Blinking, then her pose's eyelids (so physics sees the eyes she really has)
        _eyeBlink?.Update(m, dt);
        if (_eyeScale < 0.999f)
            foreach (int p in _eyeBlinkParameters) m.SetParameter(p, m.Values[p] * _eyeScale);

        // Looking (Live2D's sample app amounts; her model only has the eyeballs)
        _look.Update(dt);
        float lx = _look.X, ly = _look.Y;
        m.AddParameter(_eyeBallX, lx);
        m.AddParameter(_eyeBallY, ly);
        m.AddParameter(_angleX, lx * 30f);
        m.AddParameter(_angleY, ly * 30f);
        m.AddParameter(_angleZ, lx * ly * -30f);
        m.AddParameter(_bodyAngleX, lx * 10f);

        _breath.Update(m, dt);
        _physics?.Evaluate(m, dt);

        // Her mouth: the app's value wins (smooth steps between closed, half and open)
        _mouth += (_mouthTarget - _mouth) * (1f - MathF.Exp(-dt * 18f));
        if (MathF.Abs(_mouth - _mouthTarget) < 0.01f) _mouth = _mouthTarget;
        foreach (int p in _mouthParameters) m.SetParameter(p, _mouth);

        m.Update();
    }

    /// <summary>
    /// Model units -> clip space for a width x height picture showing the top `view` of her (1 = all), centred,
    /// head near the top. Row 0 of the picture is its top (y is flipped for reading the pixels back).
    /// Column-major 4x4, for glUniformMatrix4fv.
    /// </summary>
    public float[] Matrix(int width, int height, double view, double scale, double offsetY)
    {
        double w = Math.Max(1, width), h = Math.Max(1, height);
        view = Math.Clamp(view, 0.1, 1);
        double bw = Math.Max(BoundsWidth, 1), bh = Math.Max(BoundsHeight, 1);
        double s = Math.Min(w / (bw * SideRoom), h / (bh * (view + HeadRoom))) * scale;
        double tx = w / 2 - (BoundsX + bw / 2) * s;
        double ty = h - (BoundsY + bh * view) * s + offsetY * h;
        double ppu = Model.PixelsPerUnit;

        // Picture pixels: px = tx + (x * ppu + originX) * s, py = ty + (originY - y * ppu) * s; then -1..1
        var m = new float[16];
        m[0] = (float)(2 * ppu * s / w);
        m[5] = (float)(-2 * ppu * s / h);
        m[10] = 1;
        m[12] = (float)(2 * (tx + Model.OriginX * s) / w - 1);
        m[13] = (float)(2 * (ty + Model.OriginY * s) / h - 1);
        m[15] = 1;
        return m;
    }

    public void Dispose() => Model.Dispose();
}
