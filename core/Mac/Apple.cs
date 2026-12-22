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
        Runtime = "/usr/lib/libobjc.A.dylib", Base = "/usr/lib/libSystem.B.dylib";

    [StructLayout(LayoutKind.Sequential)] internal struct Point { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public double X, Y, Width, Height; }
    [StructLayout(LayoutKind.Sequential)] struct Range { public nint Start, Length; }

    // ---- CoreFoundation ---------------------------------------------------------------------------------

    [LibraryImport(Core)] internal static partial void CFRelease(nint item);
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

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Done(Block* block, nint item, nint error)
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
    static nint Await(Action<nint> call, out string problem)
    {
        var answer = new Answer();
        var block = new Block { Kind = Symbol(Base, "_NSConcreteStackBlock"), Flags = 1 << 30, Invoke = (nint)(delegate* unmanaged[Cdecl]<Block*, nint, nint, void>)&Done, Shape = shape, Answer = GCHandle.ToIntPtr(GCHandle.Alloc(answer)) };
        call((nint)(&block));
        if (!answer.Ready.Wait(TimeSpan.FromSeconds(4))) lock (answer) if (!answer.Ready.IsSet) { answer.Late = true; problem = "O macOS não respondeu."; return 0; }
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

    /// <summary>Uma imagem da tela, com o ponteiro do mouse.</summary>
    internal static nint Photo(nint filter, int width, int height, out string problem)
    {
        nint options = Tell(Tell(Class("SCStreamConfiguration"), "alloc"), "init");
        try
        {
            Tell(options, "setWidth:", width); Tell(options, "setHeight:", height); Tell(options, "setShowsCursor:", 1);
            Tell(options, "setColorSpaceName:", Constant(Graphics, "kCGColorSpaceSRGB"));
            return Await(block => Tell(Class("SCScreenshotManager"), "captureImageWithFilter:configuration:completionHandler:", filter, options, block), out problem);
        }
        finally { objc_release(options); }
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

    static nint Canvas(int* data, int width, int height)
    {
        // Azul, verde, vermelho e um byte sem uso: a mesma ordem do Windows.
        nint context = CGBitmapContextCreate(data, width, height, 8, width * 4, space.Value, 0x2006);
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

    internal static nint Image(int[] from, int width, int height)
    {
        fixed (int* data = from)
        {
            nint context = Canvas(data, width, height), image = CGBitmapContextCreateImage(context);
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
