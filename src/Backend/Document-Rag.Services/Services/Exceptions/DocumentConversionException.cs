namespace Document_Rag.Services.Services.Exceptions;

public class DocumentConversionException(string message, Exception inner) : Exception(message, inner);
