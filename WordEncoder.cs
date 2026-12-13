namespace GlyphScannerTest;

// Draw the single canonical representative of a rotation-safe codeword.
internal static class WordEncoder
{
    internal static GlyphOutlineVerifier.Template Encode(string word)
    {
        var chosen=GlyphRotationCodebook.Encode(word,out int n);
        return GlyphOutlineVerifier.Build(n,WordDecoder.Edges(n),chosen);
    }
}
