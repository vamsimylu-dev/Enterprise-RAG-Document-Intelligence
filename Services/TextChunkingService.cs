
using LargeDocumentRAG.Models;

namespace LargeDocumentRAG.Services;

public class TextChunkingService
{
    public List<DocumentChunk> SplitIntoChunks(
        string text,
        string documentName,
        int chunkSize = 1000,
        int overlap = 200)
    {
        var chunks = new List<DocumentChunk>();

        if (string.IsNullOrWhiteSpace(text))
            return chunks;

        if (chunkSize <= 0)
            throw new ArgumentException("Chunk size must be positive.");

        if (overlap < 0 || overlap >= chunkSize)
            throw new ArgumentException("Invalid overlap.");

        int currentPage = 1;
        int start = 0;

        while (start < text.Length)
        {
            int length = Math.Min(chunkSize, text.Length - start);

            string content = text.Substring(start, length);

            // Find page number from page markers.
            int markerIndex = content.LastIndexOf("[Page ");

            if (markerIndex >= 0)
            {
                int endIndex = content.IndexOf(']', markerIndex);

                if (endIndex > markerIndex)
                {
                    string pageText = content.Substring(
                        markerIndex + 6,
                        endIndex - markerIndex - 6);

                    if (int.TryParse(pageText, out int page))
                        currentPage = page;
                }
            }

            chunks.Add(new DocumentChunk
            {
                DocumentName = documentName,
                ChunkId = chunks.Count + 1,
                PageNumber = currentPage,
                Content = content
            });

            start += chunkSize - overlap;
        }

        foreach (var chunk in chunks)
        {
            chunk.TotalChunks = chunks.Count;
        }

        return chunks;
    }
}
