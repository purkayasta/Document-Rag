ALTER TABLE rag.Document
    ADD COLUMN Status      VARCHAR(20)  NOT NULL DEFAULT 'Pending',
    ADD COLUMN Error       TEXT             NULL,
    ADD COLUMN ProcessedAt TIMESTAMPTZ      NULL;
