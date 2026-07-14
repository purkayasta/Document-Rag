CREATE EXTENSION IF NOT EXISTS vector;   -- installed in public; the vector type is usable unqualified
CREATE SCHEMA IF NOT EXISTS rag;

-- Native enum type for Message.Role. DO block keeps the script idempotent (CREATE TYPE has no IF NOT EXISTS).
DO $$ BEGIN
    CREATE TYPE rag.message_role AS ENUM ('user', 'assistant');
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;
