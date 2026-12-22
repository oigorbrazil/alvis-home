using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>As chamadas ao macOS: funções C e mensagens do Objective-C, sem nenhum pacote.</summary>
static unsafe partial class Apple
{
    const string Frameworks = "/System/Library/Frameworks/";
    const string Core = Frameworks + "CoreFoundation.framework/CoreFoundation", Graphics = Frameworks + "CoreGraphics.framework/CoreGraphics",
        Pictures = Frameworks + "ImageIO.framework/ImageIO", Services = Frameworks + "ApplicationServices.framework/ApplicationServices",
        Machine = Frameworks + "SystemConfiguration.framework/SystemConfiguration", Capture = Frameworks + "ScreenCaptureKit.framework/ScreenCaptureKit",
        Media = Frameworks + "CoreMedia.framework/CoreMedia", Video = Frameworks + "CoreVideo.framework/CoreVideo",
        Runtime = "/usr/lib/libobjc.A.dylib", Base = "/usr/lib/libSystem.B.dylib";

    [StructLayout(LayoutKind.Sequential)] internal struct Point { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public double X, Y, Width, Height; }
    [StructLayout(LayoutKind.Sequential)] struct Range { public nint Start, Length; }

    // ---- CoreFoundation ---------------------------------------------------------------------------------

    [LibraryImport(Core)] internal static partial void CFRelease(nint item);
    [LibraryImport(Core)] internal static partial nint CFRetain(nint item);
    [LibraryImport(Core)] private static partial nint CFStringCreateWithCharacters(nint allocator, char* text, nint length);
    [LibraryImport(Core)] private static partial nint CFStringGetLength(nint text);
    [LibraryImport(Core)] private static partial void CFStringGetCharacters(nint text, Range range, char* into);
    [LibraryImport(Core)] private static partial nint CFNumberCreate(nint allocator, nint type, double* value);
    [LibraryImport(Core)] private static partial nint CFDictionaryCreate(nint allocator, nint* keys, nint* values, nint count, nint keyCalls, nint valueCalls);
    [LibraryImport(Core)] private static partial nint CFDictionaryGetValue(nint dictionary, nint key);
    [LibraryImport(Core)] private static partial byte CFBooleanGetValue(nint value);
    [LibraryImport(Core)] private static partial nint CFDataCreateMutable(nint allocator, nint most);
    [LibraryImport(Core)] private static partial nint CFDataGetLength(nint data);
    [LibraryImport(Core)] private static partial byte* CFDataGetBytePtr(nint data);

    internal static nint Text(string text) { fixed (char* at = text) return CFStringCreateWithCharacters(0, at, text.Length); }
    internal static string Text(nint text)
    {
        if (text == 0) return "";
        var letters = new char[CFStringGetLength(text)];
        fixed (char* at = letters) CFStringGetCharacters(text, new() { Length = letters.Length }, at);
        return new(letters);
    }

    /// <summary>O endereço de uma constante do sistema.</summary>
    static nint Symbol(string library, string name) => NativeLibrary.GetExport(NativeLibrary.Load(library), name);
    /// <summary>Uma constante que é ela mesma um objeto, como um texto.</summary>
    internal static nint Constant(string library, string name) => *(nint*)Symbol(library, name);

    static nint One(nint key, nint value) => CFDictionaryCreate(0, &key, &value, 1, Symbol(Core, "kCFTypeDictionaryKeyCallBacks"), Symbol(Core, "kCFTypeDictionaryValueCallBacks"));

    // ---- Sobre este Mac ---------------------------------------------------------------------------------

    [LibraryImport(Machine)] private static partial nint SCDynamicStoreCopyComputerName(nint store, nint encoding);
    internal static string ComputerName()
    {
        nint name = SCDynamicStoreCopyComputerName(0, 0);
        try { return Text(name).Trim(); } finally { if (name != 0) CFRelease(name); }
    }

    [LibraryImport(Graphics)] private static partial nint CGSessionCopyCurrentDictionary();
    /// <summary>A tela de bloqueio está na frente, ou outra pessoa está usando o Mac.</summary>
    internal static bool Locked()
    {
        nint session = CGSessionCopyCurrentDictionary();
        if (session == 0) return false;
        bool Says(string key, bool absent)
        {
            nint name = Text(key), value = CFDictionaryGetValue(session, name);
            CFRelease(name);
            return value == 0 ? absent : CFBooleanGetValue(value) != 0;
        }
        try { return Says("CGSSessionScreenIsLocked", false) || !Says("kCGSSessionOnConsoleKey", true); }
        finally { CFRelease(session); }
    }

    // ---- Permissões -------------------------------------------------------------------------------------

    [LibraryImport(Graphics)] private static partial byte CGPreflightScreenCaptureAccess();
    [LibraryImport(Graphics)] private static partial byte CGRequestScreenCaptureAccess();
    [LibraryImport(Services)] private static partial byte AXIsProcessTrusted();
    [LibraryImport(Services)] private static partial byte AXIsProcessTrustedWithOptions(nint options);

    internal static bool SeesScreen => CGPreflightScreenCaptureAccess() != 0;
    internal static bool UsesMouse => AXIsProcessTrusted() != 0;
    /// <summary>Põe o Alvis Home na lista de Ajustes e, na primeira vez, mostra o pedido do sistema.</summary>
    internal static void AskScreen() => CGRequestScreenCaptureAccess();
    internal static void AskMouse()
    {
        nint options = One(Constant(Services, "kAXTrustedCheckOptionPrompt"), Constant(Core, "kCFBooleanTrue"));
        AXIsProcessTrustedWithOptions(options);
        CFRelease(options);
    }

    // ---- Objective-C ------------------------------------------------------------------------------------

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(Runtime)] internal static partial nint objc_autoreleasePoolPush();
    [LibraryImport(Runtime)] internal static partial void objc_autoreleasePoolPop(nint pool);
    [LibraryImport(Runtime)] internal static partial nint objc_retain(nint item);
    [LibraryImport(Runtime)] internal static partial void objc_release(nint item);
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial nint Send0(nint to, nint what);
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial nint Send1(nint to, nint what, nint a);
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial nint Send2(nint to, nint what, nint a, nint b);
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial nint Send3(nint to, nint what, nint a, nint b, nint c);

    internal static nint Class(string name) => objc_getClass(name);
    internal static nint Tell(nint to, string what) => Send0(to, sel_registerName(what));
    internal static nint Tell(nint to, string what, nint a) => Send1(to, sel_registerName(what), a);
    internal static nint Tell(nint to, string what, nint a, nint b) => Send2(to, sel_registerName(what), a, b);
    internal static nint Tell(nint to, string what, nint a, nint b, nint c) => Send3(to, sel_registerName(what), a, b, c);

    // Um bloco do Objective-C que devolve um objeto ou um erro. O sistema o copia, então ele pode ficar na pilha.
    [StructLayout(LayoutKind.Sequential)] struct Block { public nint Kind; public int Flags, Reserved; public nint Invoke; public nint Shape; public nint Answer; }
    [StructLayout(LayoutKind.Sequential)] struct BlockShape { public nint Reserved, Size, Signature; }
    static readonly nint shape = Shape();
    static nint Shape()
    {
        var made = (BlockShape*)NativeMemory.AllocZeroed((nuint)sizeof(BlockShape));
        (made->Size, made->Signature) = (sizeof(Block), Marshal.StringToCoTaskMemUTF8("v24@?0@8@16"));
        return (nint)made;
    }

    sealed class Answer { internal nint Item; internal string Problem = ""; internal bool Late; internal readonly ManualResetEventSlim Ready = new(); }

    /// <summary>A resposta de quem só diz se houve um erro.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Told(Block* block, nint error) => Hear(block, 0, error);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Done(Block* block, nint item, nint error) => Hear(block, item, error);
    static void Hear(Block* block, nint item, nint error)
    {
        var handle = GCHandle.FromIntPtr(block->Answer);
        var answer = (Answer)handle.Target!;
        handle.Free();
        lock (answer)
        {
            if (!answer.Late && item != 0) answer.Item = objc_retain(item);
            if (item == 0 && error != 0) answer.Problem = Text(Tell(error, "localizedDescription"));
        }
        answer.Ready.Set();
    }

    /// <summary>Chama algo que responde em outra linha de execução e espera a resposta. Quem recebe o objeto o solta.</summary>
    const string Mute = "O macOS não respondeu.";
    static nint Await(Action<nint> call, out string problem, bool alone = false)
    {
        var answer = new Answer();
        var block = new Block { Kind = Symbol(Base, "_NSConcreteStackBlock"), Flags = 1 << 30, Invoke = alone ? (nint)(delegate* unmanaged[Cdecl]<Block*, nint, void>)&Told : (nint)(delegate* unmanaged[Cdecl]<Block*, nint, nint, void>)&Done, Shape = shape, Answer = GCHandle.ToIntPtr(GCHandle.Alloc(answer)) };
        call((nint)(&block));
        if (!answer.Ready.Wait(TimeSpan.FromSeconds(4))) lock (answer) if (!answer.Ready.IsSet) { answer.Late = true; problem = Mute; return 0; }
        problem = answer.Problem;
        return answer.Item;
    }

    // ---- Tela -------------------------------------------------------------------------------------------

    [LibraryImport(Graphics)] private static partial int CGGetActiveDisplayList(uint most, uint* displays, uint* count);
    [LibraryImport(Graphics)] private static partial uint CGMainDisplayID();
    [LibraryImport(Graphics)] internal static partial Rect CGDisplayBounds(uint display);
    [LibraryImport(Graphics)] private static partial nint CGDisplayCopyDisplayMode(uint display);
    [LibraryImport(Graphics)] private static partial nint CGDisplayModeGetPixelWidth(nint mode);
    [LibraryImport(Graphics)] private static partial nint CGDisplayModeGetPixelHeight(nint mode);
    [LibraryImport(Graphics)] private static partial void CGDisplayModeRelease(nint mode);

    /// <summary>As telas ligadas, com a principal primeiro.</summary>
    internal static uint[] Displays()
    {
        var all = stackalloc uint[16]; uint count = 0;
        if (CGGetActiveDisplayList(16, all, &count) != 0) return [];
        uint main = CGMainDisplayID();
        return [.. new ReadOnlySpan<uint>(all, (int)count).ToArray().OrderByDescending(d => d == main).ThenBy(d => CGDisplayBounds(d).X)];
    }

    internal static (int Width, int Height) Pixels(uint display)
    {
        nint mode = CGDisplayCopyDisplayMode(display);
        if (mode == 0) { var bounds = CGDisplayBounds(display); return ((int)bounds.Width, (int)bounds.Height); }
        try { return ((int)CGDisplayModeGetPixelWidth(mode), (int)CGDisplayModeGetPixelHeight(mode)); } finally { CGDisplayModeRelease(mode); }
    }

    /// <summary>O pedido de imagem de uma tela inteira, com tudo o que está nela. Zero quando ela não existe mais ou falta permissão.</summary>
    internal static nint Filter(uint display, out string problem)
    {
        NativeLibrary.Load(Capture);
        nint content = Await(block => Tell(Class("SCShareableContent"), "getShareableContentExcludingDesktopWindows:onScreenWindowsOnly:completionHandler:", 0, 1, block), out problem);
        if (content == 0) return 0;
        try
        {
            nint all = Tell(content, "displays"), count = Tell(all, "count");
            for (nint i = 0; i < count; i++)
            {
                nint one = Tell(all, "objectAtIndex:", i);
                if ((uint)Tell(one, "displayID") == display) return Tell(Tell(Class("SCContentFilter"), "alloc"), "initWithDisplay:excludingWindows:", one, Tell(Class("NSArray"), "array"));
            }
            problem = "A tela não foi encontrada.";
            return 0;
        }
        finally { objc_release(content); }
    }

    static nint Options(int width, int height, bool pointer)
    {
        nint options = Tell(Tell(Class("SCStreamConfiguration"), "alloc"), "init");
        Tell(options, "setWidth:", width); Tell(options, "setHeight:", height); Tell(options, "setShowsCursor:", pointer ? 1 : 0);
        Tell(options, "setColorSpaceName:", Constant(Graphics, "kCGColorSpaceSRGB"));
        return options;
    }

    /// <summary>Uma imagem da tela, com ou sem o ponteiro do mouse.</summary>
    internal static nint Photo(nint filter, int width, int height, bool pointer, out string problem)
    {
        nint options = Options(width, height, pointer);
        try
        {
            return Await(block => Tell(Class("SCScreenshotManager"), "captureImageWithFilter:configuration:completionHandler:", filter, options, block), out problem);
        }
        finally { objc_release(options); }
    }

    // ---- Tela sem parar ---------------------------------------------------------------------------------

    /// <summary>Uma fração de segundo, como o CoreMedia a guarda.</summary>
    [StructLayout(LayoutKind.Sequential)] struct Moment { public long Value; public int Scale; public uint Flags; public long Epoch; }
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial nint SendMoment(nint to, nint what, Moment a);
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial nint Send4(nint to, nint what, nint a, nint b, nint c, nint* d);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint parent, string name, nint extra);
    [LibraryImport(Runtime)] private static partial void objc_registerClassPair(nint made);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addMethod(nint to, nint what, nint code, string types);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getProtocol(string name);
    [LibraryImport(Runtime)] private static partial byte class_addProtocol(nint to, nint protocol);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addIvar(nint to, string name, nint size, byte align, string type);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint object_setInstanceVariable(nint item, string name, nint value);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint object_getInstanceVariable(nint item, string name, nint* value);
    [LibraryImport(Base, StringMarshalling = StringMarshalling.Utf8)] private static partial nint dispatch_queue_create(string name, nint kind);
    [LibraryImport(Base)] private static partial void dispatch_sync_f(nint queue, nint context, nint work);
    [LibraryImport(Base)] private static partial void dispatch_release(nint item);
    [LibraryImport(Media)] private static partial nint CMSampleBufferGetImageBuffer(nint sample);
    [LibraryImport(Video)] private static partial int CVPixelBufferLockBaseAddress(nint picture, ulong how);
    [LibraryImport(Video)] private static partial int CVPixelBufferUnlockBaseAddress(nint picture, ulong how);
    [LibraryImport(Video)] private static partial byte* CVPixelBufferGetBaseAddress(nint picture);
    [LibraryImport(Video)] private static partial nint CVPixelBufferGetBytesPerRow(nint picture);
    [LibraryImport(Video)] private static partial nint CVPixelBufferGetWidth(nint picture);
    [LibraryImport(Video)] private static partial nint CVPixelBufferGetHeight(nint picture);

    /// <summary>A classe que recebe as imagens. O ScreenCaptureKit só entrega a um objeto do Objective-C, então ela é montada aqui.</summary>
    static readonly Lazy<nint> listener = new(() =>
    {
        NativeLibrary.Load(Capture);
        nint made = objc_allocateClassPair(Class("NSObject"), "AlvisHomeListener", 0);
        class_addIvar(made, "flow", 8, 3, "^v");
        class_addMethod(made, sel_registerName("stream:didOutputSampleBuffer:ofType:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, void>)&Came, "v@:@^vq");
        class_addMethod(made, sel_registerName("stream:didStopWithError:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void>)&Fell, "v@:@@");
        foreach (var name in new[] { "SCStreamOutput", "SCStreamDelegate" }) if (objc_getProtocol(name) is not 0 and var protocol) class_addProtocol(made, protocol);
        objc_registerClassPair(made);
        return made;
    });
    internal static nint Listener(nint flow)
    {
        nint made = Tell(Tell(listener.Value, "alloc"), "init");
        object_setInstanceVariable(made, "flow", flow);
        return made;
    }
    static object? Whose(nint self) { nint flow; object_getInstanceVariable(self, "flow", &flow); return GCHandle.FromIntPtr(flow).Target; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Came(nint self, nint what, nint stream, nint sample, nint kind)
    {
        // Sem mudança na tela, o macOS manda um aviso sem imagem.
        if (kind == 0 && CMSampleBufferGetImageBuffer(sample) is not 0 and var picture) (Whose(self) as Flow)?.Take(picture);
        else if (kind == 1) (Whose(self) as Ear)?.Take(sample);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Fell(nint self, nint what, nint stream, nint error) => (Whose(self) as Flow)?.Stop(error == 0 ? "" : Text(Tell(error, "localizedDescription")));

    /// <summary>Começa a receber a tela. Zero quando o macOS não deixa.</summary>
    internal static nint Stream(nint filter, int width, int height, bool pointer, nint listener, out nint queue, out string problem)
    {
        nint options = Options(width, height, pointer), error = 0; queue = dispatch_queue_create("app.alvis.home.tela", 0);
        SendMoment(options, sel_registerName("setMinimumFrameInterval:"), new() { Value = 1, Scale = 120, Flags = 1 });
        Tell(options, "setPixelFormat:", 0x42475241); Tell(options, "setQueueDepth:", 5);
        nint stream = Tell(Tell(Class("SCStream"), "alloc"), "initWithFilter:configuration:delegate:", filter, options, listener);
        objc_release(options);
        if (stream == 0) { problem = "O macOS não abriu a tela."; return 0; }
        if ((byte)Send4(stream, sel_registerName("addStreamOutput:type:sampleHandlerQueue:error:"), listener, 0, queue, &error) == 0) { problem = error == 0 ? "O macOS não abriu a tela." : Text(Tell(error, "localizedDescription")); objc_release(stream); return 0; }
        Await(block => Tell(stream, "startCaptureWithCompletionHandler:", block), out problem, alone: true);
        if (problem == "") return stream;
        objc_release(stream);
        return 0;
    }
    /// <summary>Só o som do Mac inteiro, sem o que este programa toca.</summary>
    internal static nint SoundStream(nint filter, nint listener, out nint queue, out string problem)
    {
        nint options = Options(2, 2, false), error = 0; queue = dispatch_queue_create("app.alvis.home.som", 0);
        SendMoment(options, sel_registerName("setMinimumFrameInterval:"), new() { Value = 1, Scale = 1, Flags = 1 });
        Tell(options, "setCapturesAudio:", 1); Tell(options, "setExcludesCurrentProcessAudio:", 1); Tell(options, "setSampleRate:", SoundQueue.Rate); Tell(options, "setChannelCount:", 2);
        nint stream = Tell(Tell(Class("SCStream"), "alloc"), "initWithFilter:configuration:delegate:", filter, options, listener);
        objc_release(options);
        if (stream == 0) { problem = "O macOS não abriu o som."; return 0; }
        // A imagem também precisa de quem a receba, senão o sistema reclama de cada uma.
        foreach (nint kind in new nint[] { 1, 0 })
            if ((byte)Send4(stream, sel_registerName("addStreamOutput:type:sampleHandlerQueue:error:"), listener, kind, queue, &error) == 0) { problem = error == 0 ? "O macOS não abriu o som." : Text(Tell(error, "localizedDescription")); objc_release(stream); return 0; }
        Await(block => Tell(stream, "startCaptureWithCompletionHandler:", block), out problem, alone: true);
        if (problem == "") return stream;
        objc_release(stream);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct SoundPart { public uint Channels, Size; public float* Data; }
    [StructLayout(LayoutKind.Sequential)] struct SoundParts { public uint Count; public SoundPart First, Second; }
    [LibraryImport(Media)] private static partial int CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(nint sample, nint* need, SoundParts* into, nint room, nint a, nint b, uint flags, nint* block);

    /// <summary>O ScreenCaptureKit entrega números de -1 a 1, com cada canal em separado ou os dois juntos.</summary>
    internal static short[] Samples(nint sample)
    {
        SoundParts parts; nint block = 0;
        if (CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(sample, null, &parts, sizeof(SoundParts), 0, 0, 0, &block) != 0) return [];
        try
        {
            var left = parts.First; bool joined = left.Channels == 2; float* right = joined ? left.Data + 1 : parts.Count > 1 ? parts.Second.Data : left.Data; int step = joined ? 2 : 1;
            if (left.Data == null || right == null) return [];
            var made = new short[left.Size / 4 / step * 2];
            for (int i = 0; i < made.Length / 2; i++) { made[i * 2] = (short)(Math.Clamp(left.Data[i * step], -1, 1) * 32767); made[i * 2 + 1] = (short)(Math.Clamp(right[i * step], -1, 1) * 32767); }
            return made;
        }
        finally { if (block != 0) CFRelease(block); }
    }

    internal static bool Halt(nint stream) { if (stream == 0) return true; Await(block => Tell(stream, "stopCaptureWithCompletionHandler:", block), out var problem, alone: true); return problem != Mute; }
    /// <summary>Espera terminar o que já estava na fila.</summary>
    internal static void Quiet(nint queue) { if (queue != 0) dispatch_sync_f(queue, 0, (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Passed); }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Passed(nint context) { }
    internal static void Drop(nint queue) { if (queue != 0) dispatch_release(queue); }

    internal static void Copy(nint picture, int[] into, int width, int height)
    {
        CVPixelBufferLockBaseAddress(picture, 1);
        try
        {
            byte* from = CVPixelBufferGetBaseAddress(picture); nint stride = CVPixelBufferGetBytesPerRow(picture);
            int wide = (int)Math.Min(width, CVPixelBufferGetWidth(picture)), tall = (int)Math.Min(height, CVPixelBufferGetHeight(picture));
            if (from == null) return;
            for (int y = 0; y < tall; y++) new ReadOnlySpan<int>(from + y * stride, wide).CopyTo(into.AsSpan(y * width));
        }
        finally { CVPixelBufferUnlockBaseAddress(picture, 1); }
    }

    // ---- Cursor -----------------------------------------------------------------------------------------

    [LibraryImport(Graphics)] internal static partial int CGCursorIsVisible();
    [LibraryImport(Graphics)] private static partial nint CGImageGetWidth(nint image);
    [LibraryImport(Graphics)] private static partial nint CGImageGetHeight(nint image);
    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")] private static partial Point SendPoint(nint to, nint what);

    /// <summary>O desenho do cursor de qualquer programa. Nulo quando o macOS não o mostra.</summary>
    internal static PointerShape? Cursor()
    {
        nint cursor = Tell(Class("NSCursor"), "currentSystemCursor"), picture = cursor == 0 ? 0 : Tell(cursor, "image");
        if (picture == 0) return null;
        var size = SendPoint(picture, sel_registerName("size")); var hot = SendPoint(cursor, sel_registerName("hotSpot"));
        nint image = Tell(picture, "CGImageForProposedRect:context:hints:", 0, 0, 0);
        if (image == 0 || size.X < 1 || size.Y < 1) return null;
        // Dois pontos de imagem para cada ponto da tela: nítido também em uma tela Retina.
        double dense = Math.Min(2, Math.Min(256 / size.X, 256 / size.Y)); int w = Math.Max(1, (int)(size.X * dense)), h = Math.Max(1, (int)(size.Y * dense));
        var data = new int[w * h];
        fixed (int* at = data)
        {
            nint context = Canvas(at, w, h, 0, 0x2002);
            CGContextSetInterpolationQuality(context, 3); CGContextDrawImage(context, new() { Width = w, Height = h }, image); CGContextRelease(context);
        }
        return new(w, h, (int)Math.Clamp(hot.X * dense, 0, w - 1), (int)Math.Clamp(hot.Y * dense, 0, h - 1), data, dense);
    }

    // ---- Imagens ----------------------------------------------------------------------------------------

    [LibraryImport(Graphics)] private static partial nint CGColorSpaceCreateDeviceRGB();
    [LibraryImport(Graphics)] private static partial nint CGBitmapContextCreate(int* data, nint width, nint height, nint bits, nint stride, nint space, uint layout);
    [LibraryImport(Graphics)] private static partial nint CGBitmapContextCreateImage(nint context);
    [LibraryImport(Graphics)] private static partial void CGContextDrawImage(nint context, Rect where, nint image);
    [LibraryImport(Graphics)] private static partial void CGContextSetInterpolationQuality(nint context, int quality);
    [LibraryImport(Graphics)] private static partial void CGContextRelease(nint context);
    [LibraryImport(Graphics)] internal static partial void CGImageRelease(nint image);
    [LibraryImport(Pictures)] private static partial nint CGImageDestinationCreateWithData(nint data, nint kind, nint count, nint options);
    [LibraryImport(Pictures)] private static partial void CGImageDestinationAddImage(nint destination, nint image, nint options);
    [LibraryImport(Pictures)] private static partial byte CGImageDestinationFinalize(nint destination);

    static readonly Lazy<nint> space = new(CGColorSpaceCreateDeviceRGB);

    static nint Canvas(int* data, int width, int height, int stride = 0, uint layout = 0x2006)
    {
        // Azul, verde, vermelho e um byte sem uso: a mesma ordem do Windows.
        nint context = CGBitmapContextCreate(data, width, height, 8, (stride == 0 ? width : stride) * 4, space.Value, layout);
        return context != 0 ? context : throw new ExternalException("O macOS não preparou a imagem.");
    }

    internal static void Draw(nint image, int[] into, int width, int height)
    {
        fixed (int* data = into)
        {
            nint context = Canvas(data, width, height);
            CGContextSetInterpolationQuality(context, 2);
            CGContextDrawImage(context, new() { Width = width, Height = height }, image);
            CGContextRelease(context);
        }
    }

    internal static nint Image(int[] from, int width, System.Drawing.Rectangle part)
    {
        fixed (int* data = from)
        {
            nint context = Canvas(data + (long)part.Y * width + part.X, part.Width, part.Height, width), image = CGBitmapContextCreateImage(context);
            CGContextRelease(context);
            return image != 0 ? image : throw new ExternalException("O macOS não preparou a imagem.");
        }
    }

    internal static void Jpeg(nint image, double quality, MemoryStream output)
    {
        nint data = CFDataCreateMutable(0, 0), kind = Text("public.jpeg"), level = CFNumberCreate(0, 13, &quality);
        nint options = One(Constant(Pictures, "kCGImageDestinationLossyCompressionQuality"), level), destination = CGImageDestinationCreateWithData(data, kind, 1, 0);
        try
        {
            if (destination == 0) throw new ExternalException("O macOS não gerou a imagem.");
            CGImageDestinationAddImage(destination, image, options);
            if (CGImageDestinationFinalize(destination) == 0) throw new ExternalException("O macOS não gerou a imagem.");
            output.Write(new ReadOnlySpan<byte>(CFDataGetBytePtr(data), (int)CFDataGetLength(data)));
        }
        finally { foreach (nint item in new[] { destination, options, level, kind, data }) if (item != 0) CFRelease(item); }
    }

    // ---- Mouse e teclado --------------------------------------------------------------------------------

    [LibraryImport(Graphics)] private static partial nint CGEventSourceCreate(int state);
    [LibraryImport(Graphics)] private static partial void CGEventSourceSetLocalEventsSuppressionInterval(nint source, double seconds);
    [LibraryImport(Graphics)] internal static partial nint CGEventCreateMouseEvent(nint source, uint type, Point at, uint button);
    [LibraryImport(Graphics)] internal static partial nint CGEventCreateKeyboardEvent(nint source, ushort key, byte down);
    [LibraryImport(Graphics)] internal static partial nint CGEventCreateScrollWheelEvent2(nint source, uint unit, uint count, int first, int second, int third);
    [LibraryImport(Graphics)] internal static partial void CGEventKeyboardSetUnicodeString(nint item, nuint length, char* text);
    [LibraryImport(Graphics)] internal static partial void CGEventSetFlags(nint item, ulong flags);
    [LibraryImport(Graphics)] internal static partial void CGEventSetIntegerValueField(nint item, uint field, long value);
    [LibraryImport(Graphics)] internal static partial void CGEventPost(uint where, nint item);
    [LibraryImport(Graphics)] private static partial nint CGEventCreate(nint source);
    [LibraryImport(Graphics)] private static partial Point CGEventGetLocation(nint item);

    static readonly Lazy<nint> source = new(() =>
    {
        nint made = CGEventSourceCreate(1);
        // Sem isto, o mouse de quem está no Mac trava por um instante a cada comando.
        if (made != 0) CGEventSourceSetLocalEventsSuppressionInterval(made, 0);
        return made;
    });
    internal static nint Source => source.Value;

    internal static (double X, double Y) Mouse()
    {
        nint item = CGEventCreate(0);
        try { var at = CGEventGetLocation(item); return (at.X, at.Y); } finally { CFRelease(item); }
    }

    // ---- Área de transferência --------------------------------------------------------------------------

    const string Kit = Frameworks + "AppKit.framework/AppKit", Letters = "public.utf8-plain-text", Png = "public.png", Hidden = "org.nspasteboard.ConcealedType";
    static readonly Lazy<nint> kit = new(() => NativeLibrary.Load(Kit));
    internal static nint Board { get { _ = kit.Value; return Tell(Class("NSPasteboard"), "generalPasteboard"); } }

    /// <summary>Um texto do sistema que some junto com o autorelease pool de quem chamou.</summary>
    static nint Loose(string text) => Tell(Text(text), "autorelease");
    static byte[]? Bytes(nint data) => data == 0 || CFDataGetLength(data) is 0 ? null : new ReadOnlySpan<byte>(CFDataGetBytePtr(data), (int)CFDataGetLength(data)).ToArray();

    internal static Clip ReadBoard()
    {
        nint board = Board, types = Tell(board, "types");
        bool Has(string type) => types != 0 && (byte)Tell(types, "containsObject:", Loose(type)) != 0;
        bool secret = Has(Hidden) || Has("org.nspasteboard.TransientType");
        if (Has("public.file-url"))
        {
            nint only = Tell(Class("NSDictionary"), "dictionaryWithObject:forKey:", Constant(Core, "kCFBooleanTrue"), Constant(Kit, "NSPasteboardURLReadingFileURLsOnlyKey"));
            nint found = Tell(board, "readObjectsForClasses:options:", Tell(Class("NSArray"), "arrayWithObject:", Class("NSURL")), only);
            var files = new List<string>();
            for (nint i = 0, all = found == 0 ? 0 : Tell(found, "count"); i < all; i++) if (Text(Tell(Tell(found, "objectAtIndex:", i), "path")) is { Length: > 0 } path) files.Add(path);
            if (files.Count > 0) return new Clip(Files: [.. files]) { Secret = secret };
        }
        if (Text(Tell(board, "stringForType:", Loose(Letters))) is { Length: > 0 } text) return new Clip(text) { Secret = secret };
        byte[]? image = Has(Png) ? Bytes(Tell(board, "dataForType:", Loose(Png))) : null;
        if (image is null && Has("public.tiff") && Tell(board, "dataForType:", Loose("public.tiff")) is not 0 and var tiff && Tell(Class("NSBitmapImageRep"), "imageRepWithData:", tiff) is not 0 and var picture)
            image = Bytes(Tell(picture, "representationUsingType:properties:", 4, Tell(Class("NSDictionary"), "dictionary")));
        return new Clip(Image: Clip.IsPng(image) ? image : null) { Secret = secret };
    }

    internal static bool WriteBoard(Clip clip)
    {
        nint board = Board; Tell(board, "clearContents"); bool good = true;
        if (clip.Files is { } files)
        {
            nint all = Tell(Class("NSMutableArray"), "array");
            foreach (var file in files) Tell(all, "addObject:", Tell(Class("NSURL"), "fileURLWithPath:", Loose(file)));
            good = (byte)Tell(board, "writeObjects:", all) != 0;
        }
        else if (clip.Image is { } image)
            fixed (byte* at = image) good = (byte)Tell(board, "setData:forType:", Tell(Class("NSData"), "dataWithBytes:length:", (nint)at, image.Length), Loose(Png)) != 0;
        else good = (byte)Tell(board, "setString:forType:", Loose(clip.Text), Loose(Letters)) != 0;
        if (clip.Secret) Tell(board, "setString:forType:", Loose(""), Loose(Hidden));
        return good;
    }

    // ---- As teclas que o macOS guardaria para si --------------------------------------------------------

    [LibraryImport(Graphics)] private static partial nint CGEventTapCreate(uint where, uint place, uint how, ulong kinds, delegate* unmanaged<nint, uint, nint, nint, nint> heard, nint more);
    [LibraryImport(Graphics)] private static partial void CGEventTapEnable(nint port, byte on);
    [LibraryImport(Graphics)] private static partial long CGEventGetIntegerValueField(nint item, uint field);
    [LibraryImport(Graphics)] private static partial ulong CGEventGetFlags(nint item);
    [LibraryImport(Core)] private static partial nint CFMachPortCreateRunLoopSource(nint allocator, nint port, nint order);
    [LibraryImport(Core)] private static partial void CFMachPortInvalidate(nint port);
    [LibraryImport(Core)] private static partial nint CFRunLoopGetMain();
    [LibraryImport(Core)] private static partial void CFRunLoopAddSource(nint loop, nint source, nint mode);

    static nint port, ear; static Func<ushort, ulong, bool, bool>? take;

    /// <summary>
    /// Ouve as teclas antes do Dock e do Spotlight, para ⌘Tab e ⌘Espaço poderem ir ao outro aparelho. Precisa da mesma
    /// permissão de Acessibilidade que o uso do mouse. Chamado na linha da janela; nulo para de ouvir.
    /// </summary>
    internal static bool Hear(Func<ushort, ulong, bool, bool>? want)
    {
        take = want;
        if (want is null)
        {
            if (port == 0) return true;
            CGEventTapEnable(port, 0); CFMachPortInvalidate(port); CFRelease(ear); CFRelease(port); port = ear = 0;
            return true;
        }
        if (port != 0) return true;
        port = CGEventTapCreate(1, 0, 0, 1 << 10 | 1 << 11, &Heard, 0);
        if (port == 0) return false;
        ear = CFMachPortCreateRunLoopSource(0, port, 0);
        CFRunLoopAddSource(CFRunLoopGetMain(), ear, Constant(Core, "kCFRunLoopCommonModes"));
        CGEventTapEnable(port, 1);
        return true;
    }

    [UnmanagedCallersOnly]
    static nint Heard(nint proxy, uint kind, nint item, nint more)
    {
        // O sistema desliga quem demora a responder.
        if (kind is 0xFFFFFFFE or 0xFFFFFFFF) { if (port != 0) CGEventTapEnable(port, 1); return item; }
        try { return take?.Invoke((ushort)CGEventGetIntegerValueField(item, 9), CGEventGetFlags(item), kind == 10) == true ? 0 : item; }
        catch (Exception) { return item; }
    }

    // ---- O programa -------------------------------------------------------------------------------------

    /// <summary>Aberto na barra de menus, o programa não é adormecido pelo Mac e continua disponível.</summary>
    internal static void StayAwake()
    {
        nint pool = objc_autoreleasePoolPush(), why = Text("Alvis Home disponível para os outros aparelhos");
        objc_retain(Tell(Tell(Class("NSProcessInfo"), "processInfo"), "beginActivityWithOptions:reason:", 0x00EFFFFF, why));
        CFRelease(why); objc_autoreleasePoolPop(pool);
    }

    /// <summary>Traz o programa para a frente e, se o Mac não deixar, balança o ícone no Dock.</summary>
    internal static void Call(bool insist)
    {
        nint app = Tell(Class("NSApplication"), "sharedApplication");
        if (insist) Tell(app, "activateIgnoringOtherApps:", 1);
        if (Tell(app, "isActive") == 0) Tell(app, "requestUserAttention:", insist ? 0 : 10);
    }

    /// <summary>Deixa uma janela acima das outras, em todas as mesas e também sobre programas em tela cheia.</summary>
    internal static void Float(nint window)
    {
        Tell(window, "setLevel:", 25);
        Tell(window, "setCollectionBehavior:", 1 | 1 << 4 | 1 << 6 | 1 << 8);
        Tell(window, "setHidesOnDeactivate:", 0);
    }
}
