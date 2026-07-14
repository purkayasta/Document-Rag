CREATE UNIQUE INDEX UX_Document_ContentHash ON rag.Document (ContentHash);

-- HNSW: approximate nearest-neighbour index, available immediately (no training step like IVFFlat)
CREATE INDEX IX_DocumentChunk_Embedding ON rag.DocumentChunk
    USING hnsw (Embedding vector_cosine_ops);

CREATE INDEX IX_Document_TagsEmbedding ON rag.Document
    USING hnsw (TagsEmbedding vector_cosine_ops);
