
using UglyToad.PdfPig;

namespace LargeDocumentRAG.Services;

public class PdfReaderService
{
    public string ExtractText(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException(
                "PDF file not found.", filePath);
        }

        using var document = PdfDocument.Open(filePath);

        var extractedText = new List<string>();

        foreach (var page in document.GetPages())
        {
            extractedText.Add(
                $"[Page {page.Number}]\n{page.Text}");
        }

        return string.Join("\n\n", extractedText);
    }
}
