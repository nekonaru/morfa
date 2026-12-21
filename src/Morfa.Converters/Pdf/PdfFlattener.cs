// Flatten: the annotations and form fields a PDF shows are drawn into its pages with PDFium's FPDFPage_Flatten, so
// they can't be moved, edited or filled in any more. Hidden annotations, popups and links go: the page keeps none.
// PDFium ships with PDFtoImage; the library is loaded the same way for these calls. Every handle is released.

using System.Runtime.InteropServices;

namespace Morfa.Converters.Pdf;

internal static class PdfFlattener
{
    /// <summary>FPDF_FLATNORMALDISPLAY: what the screen shows (hidden annotations stay out).</summary>
    private const int NormalDisplay = 0;

    /// <summary>The write flags: a plain rewrite, not an incremental update.</summary>
    private const int NoIncremental = 0;

    /// <summary>FPDFPage_Flatten's failure code.</summary>
    private const int FlattenFail = 0;

    private static readonly object InitLock = new();
    private static bool _initialized;

    /// <summary>Kept alive while PDFium may call it.</summary>
    private static readonly WriteBlockCallback WriteCallback = WriteBlock;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int WriteBlockCallback(IntPtr writer, IntPtr data, uint size);

    /// <summary>FPDF_FILEWRITE: an int version, then the write function pointer.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileWriter
    {
        public int Version;
        public IntPtr Write;
    }

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern void FPDF_InitLibrary();

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr FPDF_LoadMemDocument64(byte[] data, nuint size, byte[]? password);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern void FPDF_CloseDocument(IntPtr document);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern int FPDF_GetPageCount(IntPtr document);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr FPDF_LoadPage(IntPtr document, int index);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern void FPDF_ClosePage(IntPtr page);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern int FPDFPage_Flatten(IntPtr page, int display);

    [DllImport("pdfium", CallingConvention = CallingConvention.Cdecl)]
    private static extern int FPDF_SaveAsCopy(IntPtr document, IntPtr writer, int flags);

    /// <summary>Writes <paramref name="input"/> to <paramref name="output"/> with every page flattened.</summary>
    /// <exception cref="InvalidDataException">The PDF can't be opened or a page can't be flattened.</exception>
    public static void Flatten(string input, string output, CancellationToken cancellationToken)
    {
        var bytes = File.ReadAllBytes(input);
        EnsureLibrary();
        var document = FPDF_LoadMemDocument64(bytes, (nuint)bytes.Length, null);
        if (document == IntPtr.Zero)
            throw new InvalidDataException("The PDF can't be opened (it may be damaged or password protected).");
        try
        {
            var pages = FPDF_GetPageCount(document);
            for (var index = 0; index < pages; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = FPDF_LoadPage(document, index);
                if (page == IntPtr.Zero)
                    throw new InvalidDataException($"PDFium couldn't load page {index + 1}.");
                try
                {
                    if (FPDFPage_Flatten(page, NormalDisplay) == FlattenFail)
                        throw new InvalidDataException($"PDFium couldn't flatten page {index + 1}.");
                }
                finally
                {
                    FPDF_ClosePage(page);
                }
            }

            // PDFium calls the callback while saving; the stream is found by the writer's address.
            var saved = new MemoryStream();
            {
                var writer = new FileWriter
                {
                    Version = 1,
                    Write = Marshal.GetFunctionPointerForDelegate(WriteCallback),
                };
                var writerPointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileWriter>());
                try
                {
                    Marshal.StructureToPtr(writer, writerPointer, false);
                    // The callback needs the stream: it is found through the writer's address in a map.
                    Writers[writerPointer] = saved;
                    try
                    {
                        if (FPDF_SaveAsCopy(document, writerPointer, NoIncremental) == 0)
                            throw new InvalidDataException("PDFium couldn't save the flattened PDF.");
                    }
                    finally
                    {
                        Writers.TryRemove(writerPointer, out _);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(writerPointer);
                }
            }
            File.WriteAllBytes(output, saved.ToArray());
        }
        finally
        {
            FPDF_CloseDocument(document);
        }
    }

    /// <summary>Output streams by the address of the writer PDFium passes back (one save at a time per address).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, MemoryStream> Writers = new();

    private static int WriteBlock(IntPtr writer, IntPtr data, uint size)
    {
        if (!Writers.TryGetValue(writer, out var stream))
            return 0;
        var buffer = new byte[size];
        Marshal.Copy(data, buffer, 0, (int)size);
        stream.Write(buffer, 0, (int)size);
        return 1;
    }

    /// <summary>Initializes PDFium once (it must be before any call); PDFtoImage may have done it already.</summary>
    private static void EnsureLibrary()
    {
        lock (InitLock)
        {
            if (_initialized)
                return;
            FPDF_InitLibrary();
            _initialized = true;
        }
    }
}
