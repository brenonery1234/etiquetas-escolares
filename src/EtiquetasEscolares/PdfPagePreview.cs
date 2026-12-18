using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CentralProducao.Core;
using PDFiumCore;

namespace CentralProducao.Desktop;

public sealed record PdfPageImage(BitmapSource Image, double WidthPt, double HeightPt)
{
    public string SizeLabel => $"{WidthPt * 2.54 / 72:0.##} × {HeightPt * 2.54 / 72:0.##} cm";
}

public static class PdfPagePreview
{

    public static PdfPageImage Render(string path, string expectedHash, int maxEdge, CancellationToken cancellation = default)
        => RenderPage(path, expectedHash, maxEdge, 0, cancellation, requireSinglePage: true);

    public static PdfPageImage RenderPage(string path, string expectedHash, int maxEdge, int pageIndex,
        CancellationToken cancellation = default, bool requireSinglePage = false)
    {
        cancellation.ThrowIfCancellationRequested();
        if (maxEdge is < 100 or > 3200) throw new ArgumentOutOfRangeException(nameof(maxEdge));
        if (!File.Exists(path)) throw new RuleException("PDF não encontrado. Gere a montagem novamente.");
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is <= 0 or > 67108864) throw new RuleException("PDF inválido ou grande demais para a prévia (limite: 64 MB).");
        var bytes = new byte[checked((int)input.Length)]; input.ReadExactly(bytes);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != expectedHash)
            throw new RuleException("O PDF foi alterado fora do app. Gere a montagem novamente.");
        // PDFium is process-wide and not thread-safe. Keep pinned bytes alive until the document is closed.
        lock (PdfiumAccess.Gate)
        {
            cancellation.ThrowIfCancellationRequested();
            PdfiumAccess.Initialize();
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            FpdfDocumentT? document = null; FpdfPageT? page = null; FpdfBitmapT? bitmap = null;
            try
            {
                document = fpdfview.FPDF_LoadMemDocument(pinned.AddrOfPinnedObject(), bytes.Length, null);
                if (document is null || requireSinglePage && fpdfview.FPDF_GetPageCount(document) != 1)
                    throw new RuleException("Não foi possível abrir o PDF de uma página da montagem.");
                if (pageIndex < 0 || pageIndex >= fpdfview.FPDF_GetPageCount(document))
                    throw new RuleException("Página da etiqueta não encontrada no PDF.");
                page = fpdfview.FPDF_LoadPage(document, pageIndex);
                if (page is null) throw new RuleException("Não foi possível abrir a página do PDF.");
                var w = (double)fpdfview.FPDF_GetPageWidthF(page); var h = (double)fpdfview.FPDF_GetPageHeightF(page);
                if (!double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0)
                    throw new RuleException("A página do PDF tem tamanho inválido.");
                var scale = maxEdge / Math.Max(w, h);
                var width = Math.Max(1, (int)Math.Round(w * scale)); var height = Math.Max(1, (int)Math.Round(h * scale));
                bitmap = fpdfview.FPDFBitmapCreateEx(width, height, (int)FPDFBitmapFormat.BGRA, IntPtr.Zero, 0);
                if (bitmap is null) throw new RuleException("Não foi possível carregar a imagem do PDF.");
                fpdfview.FPDFBitmapFillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                fpdfview.FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, (int)RenderFlags.RenderAnnotations);
                cancellation.ThrowIfCancellationRequested();
                var stride = fpdfview.FPDFBitmapGetStride(bitmap);
                var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
                    fpdfview.FPDFBitmapGetBuffer(bitmap), checked(stride * height), stride);
                image.Freeze(); return new(image, w, h);
            }
            finally
            {
                if (bitmap is not null) fpdfview.FPDFBitmapDestroy(bitmap);
                if (page is not null) fpdfview.FPDF_ClosePage(page);
                if (document is not null) fpdfview.FPDF_CloseDocument(document);
                pinned.Free();
            }
        }
    }
}
