using PDFiumCore;

namespace CentralProducao.Core;

// PDFium is process-wide. Rendering a shipping label and showing a PDF preview
// must use the same gate, otherwise concurrent jobs can corrupt native state.
public static class PdfiumAccess
{
    public static readonly object Gate = new();
    private static bool initialized;

    public static void Initialize()
    {
        lock (Gate)
        {
            if (initialized) return;
            fpdfview.FPDF_InitLibrary();
            initialized = true;
        }
    }
}
