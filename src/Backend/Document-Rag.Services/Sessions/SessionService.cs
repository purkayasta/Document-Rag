using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Npgsql;
using Document_Rag.Services.Infrastructure;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Models;
using Document_Rag.Services.Models.Sessions;

namespace Document_Rag.Services.Sessions;

public interface ISessionService
{
    /// <summary>Creates a new chat session.</summary>
    Task<Session> CreateSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>Retrieves a page of session summaries, most recently updated first.</summary>
    Task<PagedResult<SessionSummary>> GetSessionsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a session along with its full message history.</summary>
    Task<Session?> GetSessionWithMessagesAsync(long sessionId, CancellationToken cancellationToken = default);

    /// <summary>Renames a session's title.</summary>
    Task<Session?> RenameSessionAsync(long sessionId, string title, CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates a title from the session's conversation and saves it, if the session still has the default title
    /// and enough messages to summarise. Returns the session unchanged otherwise.
    /// </summary>
    Task<Session?> GenerateTitleAsync(long sessionId, CancellationToken cancellationToken = default);

    /// <summary>Deletes a session and its messages.</summary>
    Task<bool> DeleteSessionAsync(long sessionId, CancellationToken cancellationToken = default);

    /// <summary>Retrieves all messages for a session.</summary>
    Task<IReadOnlyList<Message>?> GetMessagesAsync(long sessionId, CancellationToken cancellationToken = default);

    /// <summary>Appends a new message to a session.</summary>
    Task<Message> AddMessageAsync(long sessionId, MessageRole role, string content,
        int? promptTokens = null, int? completionTokens = null, IReadOnlyList<CitationInput>? citations = null,
        int? searchTokens = null, CancellationToken cancellationToken = default);

    /// <summary>Checks whether a session with the given ID exists.</summary>
    Task<bool> SessionExistsAsync(long sessionId, CancellationToken cancellationToken = default);
}

public sealed class SessionService(AppDbContext db, IChatClient chatClient, ILogger<SessionService> logger) : ISessionService
{
    private const int MinMessagesForTitle = 4;
    private const int MaxTitleMessageChars = 500;
    private const int MaxTitleTranscriptChars = 3000;
    private const int MaxTitleChars = 100;

    // A cosmetic call the UI waits on after each reply; an unresponsive model must not hold the request open.
    private static readonly TimeSpan TitleTimeout = TimeSpan.FromSeconds(60);

    private const string TitleInstructions =
        "You write titles for chat conversations. Given a conversation between a user and an assistant about uploaded documents, " +
        "reply with a concise 3-6 word title that captures the topic being discussed. " +
        "Return ONLY the title. No quotes, no trailing punctuation.";

    public async Task<Session> CreateSessionAsync(CancellationToken cancellationToken = default)
    {
        var session = new Session();
        db.Sessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Created session {SessionId} ({SessionName})", session.Id, session.Title);
        return session;
    }

    public async Task<PagedResult<SessionSummary>> GetSessionsAsync(int page = 1, int pageSize = 20, CancellationToken cancellationToken = default)
    {
        (page, pageSize) = PagedResult<SessionSummary>.Normalize(page, pageSize);

        var query = db.Sessions.OrderByDescending(s => s.UpdatedAt);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new SessionSummary(
                s.Id,
                s.Title,
                s.CreatedAt,
                s.UpdatedAt,
                s.Messages.Count(),
                s.Messages
                    .Where(m => m.Role == MessageRole.Assistant)
                    .OrderByDescending(m => m.CreatedAt)
                    .Select(m => m.Content.Substring(0, Math.Min(m.Content.Length, 80)))
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

        return new PagedResult<SessionSummary>(items, page, pageSize, totalCount);
    }

    public async Task<Session?> GetSessionWithMessagesAsync(long sessionId, CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null) return null;

        session.Messages = await LoadMessagesFromDbAsync(sessionId, cancellationToken);
        return session;
    }

    public async Task<Session?> RenameSessionAsync(long sessionId, string title, CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions.FindAsync([sessionId], cancellationToken);
        if (session is null) return null;

        session.Title = title.Trim();
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Renamed session {SessionId} ({SessionName})", session.Id, session.Title);
        return session;
    }

    public async Task<Session?> GenerateTitleAsync(long sessionId, CancellationToken cancellationToken = default)
    {
        var session = await GetSessionWithMessagesAsync(sessionId, cancellationToken);
        if (session is null) return null;
        if (!session.Title.StartsWith("New Conversation")) return session;
        if (session.Messages.Count < MinMessagesForTitle) return session;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TitleTimeout);

        ChatResponse response;
        try
        {
            response = await chatClient.GetResponseAsync(
                [new ChatMessage(ChatRole.System, TitleInstructions), new ChatMessage(ChatRole.User, BuildTitleTranscript(session.Messages))],
                cancellationToken: timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Title generation for session {SessionId} did not finish within {TimeoutSeconds:0} s; keeping the current title",
                sessionId, TitleTimeout.TotalSeconds);
            return session;
        }

        var title = CleanTitle(response.Text);
        if (title.Length == 0)
        {
            logger.LogWarning("Title generation for session {SessionId} returned an empty title", sessionId);
            return session;
        }

        logger.LogInformation("Generated title for session {SessionId}: {Title}", sessionId, title);
        return await RenameSessionAsync(sessionId, title, cancellationToken);
    }

    public async Task<bool> DeleteSessionAsync(long sessionId, CancellationToken cancellationToken = default)
    {
        var session = await db.Sessions.FindAsync([sessionId], cancellationToken);
        if (session is null) return false;

        var sessionName = session.Title;
        db.Sessions.Remove(session);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Deleted session {SessionId} ({SessionName})", sessionId, sessionName);
        return true;
    }

    public async Task<IReadOnlyList<Message>?> GetMessagesAsync(long sessionId, CancellationToken cancellationToken = default)
    {
        if (!await SessionExistsAsync(sessionId, cancellationToken)) return null;

        return await LoadMessagesFromDbAsync(sessionId, cancellationToken);
    }

    public async Task<Message> AddMessageAsync(long sessionId, MessageRole role, string content,
        int? promptTokens = null, int? completionTokens = null, IReadOnlyList<CitationInput>? citations = null,
        int? searchTokens = null, CancellationToken cancellationToken = default)
    {
        var message = new Message
        {
            SessionId = sessionId,
            Role = role,
            Content = content,
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens,
            SearchTokens = searchTokens
        };
        if (citations is { Count: > 0 })
            message.Citations = await BuildCitationsAsync(citations, cancellationToken);

        // Only the session row and the new message are written; earlier messages are never loaded for writing.
        var session = await db.Sessions.FindAsync([sessionId], cancellationToken);
        if (session is not null) session.UpdatedAt = DateTime.UtcNow;

        db.Messages.Add(message);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }
                                           && message.Citations.Any(c => c.DocumentId is not null))
        {
            // A cited document was deleted or replaced after BuildCitationsAsync looked: drop the dead links and save again.
            if (!await DropMissingDocumentLinksAsync(message.Citations, cancellationToken)) throw;
            await db.SaveChangesAsync(cancellationToken);
        }

        return message;
    }

    public Task<bool> SessionExistsAsync(long sessionId, CancellationToken cancellationToken = default) =>
        db.Sessions.AnyAsync(s => s.Id == sessionId, cancellationToken);

    // A document can be deleted or replaced while its answer is being generated: keep the file name, drop the dead link.
    private async Task<List<MessageCitation>> BuildCitationsAsync(IReadOnlyList<CitationInput> citations, CancellationToken cancellationToken)
    {
        var existingIds = await GetExistingDocumentIdsAsync(citations.Select(c => c.DocumentId), cancellationToken);

        return [.. citations.Select(c => new MessageCitation
        {
            DocumentId = existingIds.Contains(c.DocumentId) ? c.DocumentId : null,
            FileName = c.FileName,
            Relevance = c.Relevance
        })];
    }

    // Returns true when at least one link pointed at a document that no longer exists and was cleared.
    private async Task<bool> DropMissingDocumentLinksAsync(IEnumerable<MessageCitation> citations, CancellationToken cancellationToken)
    {
        var linked = citations.Where(c => c.DocumentId is not null).ToList();
        var existingIds = await GetExistingDocumentIdsAsync(linked.Select(c => c.DocumentId), cancellationToken);

        var dropped = false;
        foreach (var citation in linked.Where(c => !existingIds.Contains(c.DocumentId)))
        {
            citation.DocumentId = null;
            dropped = true;
        }

        return dropped;
    }

    private async Task<HashSet<long?>> GetExistingDocumentIdsAsync(IEnumerable<long?> documentIds, CancellationToken cancellationToken)
    {
        var ids = documentIds.ToList();
        return [.. await db.Documents
            .AsNoTracking()
            .Where(d => ids.Contains((long?)d.Id))
            .Select(d => (long?)d.Id)
            .ToListAsync(cancellationToken)];
    }

    private Task<List<Message>> LoadMessagesFromDbAsync(long sessionId, CancellationToken cancellationToken) =>
        db.Messages
            .AsNoTracking()
            .Include(m => m.Citations)
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

    private static string BuildTitleTranscript(IEnumerable<Message> messages)
    {
        var ordered = messages.OrderBy(m => m.CreatedAt).ToList();
        var transcript = new StringBuilder();

        var documents = ordered.SelectMany(m => m.Citations).Select(c => c.FileName).Distinct().ToList();
        if (documents.Count > 0) transcript.AppendLine($"Documents referenced: {string.Join(", ", documents)}");

        foreach (var message in ordered)
        {
            var text = message.Content.Length > MaxTitleMessageChars ? message.Content[..MaxTitleMessageChars] : message.Content;
            var line = $"{(message.Role == MessageRole.User ? "User" : "Assistant")}: {text}";
            if (transcript.Length + line.Length > MaxTitleTranscriptChars) break;
            transcript.AppendLine(line);
        }
        return transcript.ToString();
    }

    private static string CleanTitle(string? raw)
    {
        var firstLine = raw?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        var title = firstLine.Trim('"', '\'', '*', '`', ' ').TrimEnd('.', '!', '?', ':');
        return title.Length > MaxTitleChars ? title[..MaxTitleChars] : title;
    }
}
