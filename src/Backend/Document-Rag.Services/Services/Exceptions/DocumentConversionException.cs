namespace Document_Rag.Services.Services.Exceptions;

public sealed class DocumentConversionException(string message, Exception inner) : Exception(message, inner);
