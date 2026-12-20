namespace Document_Rag.Services.Models.Ingestion;

public sealed record PdfWord(string Text, double Left, double Right, double Bottom, double Top, double FontSize)
{
    public double CenterY => (Top + Bottom) / 2;
    public double CenterX => (Left + Right) / 2;
}
