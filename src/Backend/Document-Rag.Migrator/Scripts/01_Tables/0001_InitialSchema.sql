CREATE TABLE rag.Document (
    Id              BIGINT          GENERATED ALWAYS AS IDENTITY,
    FileName        VARCHAR(500)    NOT NULL,
    StoredPath      VARCHAR(1000)   NOT NULL,
    ContentHash     VARCHAR(64)     NOT NULL,
    MarkdownContent TEXT            NOT NULL,
    Tags            jsonb               NULL,
    TagsEmbedding   vector(768)         NULL,
    CreatedAt       TIMESTAMPTZ     NOT NULL DEFAULT now(),
    UpdatedAt       TIMESTAMPTZ     NOT NULL DEFAULT now(),
    CONSTRAINT PK_Document PRIMARY KEY (Id)
);

CREATE TABLE rag.DocumentChunk (
    Id          BIGINT          GENERATED ALWAYS AS IDENTITY,
    DocumentId  BIGINT          NOT NULL,
    ChunkIndex  INT             NOT NULL,
    Content     TEXT            NOT NULL,
    Embedding   vector(768)     NOT NULL,
    CreatedAt   TIMESTAMPTZ     NOT NULL DEFAULT now(),
    UpdatedAt   TIMESTAMPTZ     NOT NULL DEFAULT now(),
    CONSTRAINT PK_DocumentChunk PRIMARY KEY (Id),
    CONSTRAINT FK_DocumentChunk_Document FOREIGN KEY (DocumentId)
        REFERENCES rag.Document (Id) ON DELETE CASCADE
);

CREATE TABLE rag.Session (
    Id                BIGINT          GENERATED ALWAYS AS IDENTITY,
    Title             VARCHAR(500)    NOT NULL DEFAULT 'New Conversation',
    AgentThreadState  jsonb               NULL,
    CreatedAt         TIMESTAMPTZ     NOT NULL DEFAULT now(),
    UpdatedAt         TIMESTAMPTZ     NOT NULL DEFAULT now(),
    CONSTRAINT PK_Session PRIMARY KEY (Id)
);

CREATE TABLE rag.Message (
    Id        BIGINT              GENERATED ALWAYS AS IDENTITY,
    SessionId BIGINT              NOT NULL,
    Role      rag.message_role    NOT NULL,
    Content   TEXT                NOT NULL,
    CreatedAt TIMESTAMPTZ         NOT NULL DEFAULT now(),
    UpdatedAt TIMESTAMPTZ         NOT NULL DEFAULT now(),
    CONSTRAINT PK_Message PRIMARY KEY (Id),
    CONSTRAINT FK_Message_Session FOREIGN KEY (SessionId)
        REFERENCES rag.Session (Id) ON DELETE CASCADE
);
