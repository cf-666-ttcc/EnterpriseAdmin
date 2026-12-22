using System.Numerics.Tensors;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public static class VectorEngineModes
{
    public const string PgVectorHnsw = "pgvector_hnsw";
    public const string SimdFloat4Array = "simd_float4_array";
    public const string InMemory = "in_memory";
    public const string Unconfigured = "unconfigured";
}

public sealed record AgentVectorStoreStatus(
    bool IsConfigured,
    bool IsConnected,
    bool IsPhysicallyIsolated,
    string? Host,
    string? DatabaseName,
    bool HasPgVectorExtension,
    bool HasPgTrgmExtension,
    string VectorEngineMode,
    string? DbaEnablePgVectorSql,
    int CollectionCount,
    int DocumentCount,
    int ChunkCount,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record VectorKnowledgeCollectionRecord(
    Guid Id,
    string Slug,
    string Name,
    string Description,
    Guid? EmbeddingProviderId,
    string EmbeddingModel,
    int VectorDimensions,
    int ChunkSize,
    int ChunkOverlap,
    string? RequiredPermission,
    int DocumentCount,
    int ChunkCount,
    bool IsEnabled,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record VectorKnowledgeDocumentRecord(
    Guid Id,
    Guid CollectionId,
    string Title,
    string SourceType,
    string? SourceUri,
    string ContentHash,
    string Status,
    int ChunkCount,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record VectorKnowledgeChunkRecord(
    Guid Id,
    Guid CollectionId,
    Guid DocumentId,
    int ChunkIndex,
    string Content,
    int TokenCount,
    string MetadataJson,
    float[]? EmbeddingValues);

public sealed record VectorKnowledgeSearchHit(
    Guid ChunkId,
    Guid CollectionId,
    string CollectionSlug,
    string CollectionName,
    Guid DocumentId,
    string DocumentTitle,
    string SourceType,
    string? SourceUri,
    int ChunkIndex,
    string Content,
    int TokenCount,
    double? VectorSimilarity,
    double? KeywordScore,
    double RrfScore);

public interface IAgentVectorKnowledgeStore
{
    Task<AgentVectorStoreStatus> GetStatusAsync(bool forceRefresh, CancellationToken ct);
    Task<IReadOnlyList<VectorKnowledgeCollectionRecord>> ListCollectionsAsync(bool onlyEnabled, CancellationToken ct);
    Task<VectorKnowledgeCollectionRecord?> GetCollectionByIdAsync(Guid id, CancellationToken ct);
    Task<VectorKnowledgeCollectionRecord?> GetCollectionBySlugAsync(string slug, CancellationToken ct);
    Task<VectorKnowledgeCollectionRecord> CreateCollectionAsync(VectorKnowledgeCollectionRecord collection, CancellationToken ct);
    Task<VectorKnowledgeCollectionRecord> UpdateCollectionAsync(VectorKnowledgeCollectionRecord collection, CancellationToken ct);
    Task DeleteCollectionAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<VectorKnowledgeDocumentRecord>> ListDocumentsAsync(Guid collectionId, CancellationToken ct);
    Task<VectorKnowledgeDocumentRecord?> GetDocumentAsync(Guid documentId, CancellationToken ct);
    Task<IReadOnlyList<VectorKnowledgeChunkRecord>> ListDocumentChunksAsync(Guid documentId, CancellationToken ct);
    Task<VectorKnowledgeDocumentRecord> UpsertDocumentWithChunksAsync(
        VectorKnowledgeDocumentRecord document,
        IReadOnlyList<VectorKnowledgeChunkRecord> chunks,
        CancellationToken ct);
    Task DeleteDocumentAsync(Guid documentId, CancellationToken ct);

    Task<IReadOnlyList<VectorKnowledgeSearchHit>> HybridSearchAsync(
        IReadOnlyList<Guid> allowedCollectionIds,
        string queryText,
        float[]? queryEmbedding,
        int topK,
        CancellationToken ct);
}

/// <summary>
/// Dedicated PostgreSQL vector store bound exclusively to ConnectionStrings:AgentVectorDb.
/// Physically isolated from AppDbContext / DefaultConnection (zero vector tables in the main database).
/// Supports native pgvector HNSW cosine operator (&lt;=&gt;) when the 'vector' extension is active,
/// and exact .NET SIMD TensorPrimitives.CosineSimilarity over real[] in the same isolated DB when
/// the DB user lacks SUPERUSER privileges to run CREATE EXTENSION vector.
/// </summary>
public sealed partial class PostgresVectorKnowledgeStore(
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<PostgresVectorKnowledgeStore> logger) : IAgentVectorKnowledgeStore, IAsyncDisposable
{
    private const int RrfK = 60;
    private const int CandidatePoolLimit = 20;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private NpgsqlDataSource? _dataSource;
    private bool _initialized;
    private bool _hasPgVector;
    private bool _hasPgTrgm;
    private string? _host;
    private string? _databaseName;

    [GeneratedRegex("^[a-zA-Z_][a-zA-Z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafePgIdentifierRegex();

    public async Task<AgentVectorStoreStatus> GetStatusAsync(bool forceRefresh, CancellationToken ct)
    {
        var rawVectorConn = configuration.GetConnectionString("AgentVectorDb");
        if (string.IsNullOrWhiteSpace(rawVectorConn))
        {
            return new AgentVectorStoreStatus(
                IsConfigured: false,
                IsConnected: false,
                IsPhysicallyIsolated: true,
                Host: null,
                DatabaseName: null,
                HasPgVectorExtension: false,
                HasPgTrgmExtension: false,
                VectorEngineMode: VectorEngineModes.Unconfigured,
                DbaEnablePgVectorSql: null,
                CollectionCount: 0,
                DocumentCount: 0,
                ChunkCount: 0,
                ErrorCode: "AGENT_KB_VECTOR_DB_UNCONFIGURED",
                ErrorMessage: "尚未配置独立向量数据库连接串（ConnectionStrings:AgentVectorDb）");
        }

        if (!ValidatePhysicalIsolation(rawVectorConn, configuration.GetConnectionString("DefaultConnection"), out var vectorBuilder, out var isolationError))
        {
            return new AgentVectorStoreStatus(
                IsConfigured: true,
                IsConnected: false,
                IsPhysicallyIsolated: false,
                Host: vectorBuilder?.Host,
                DatabaseName: vectorBuilder?.Database,
                HasPgVectorExtension: false,
                HasPgTrgmExtension: false,
                VectorEngineMode: VectorEngineModes.Unconfigured,
                DbaEnablePgVectorSql: null,
                CollectionCount: 0,
                DocumentCount: 0,
                ChunkCount: 0,
                ErrorCode: "AGENT_KB_VECTOR_DB_NOT_ISOLATED",
                ErrorMessage: isolationError);
        }

        try
        {
            var dataSource = await EnsureInitializedAsync(forceRefresh, ct);
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            await using var countCmd = new NpgsqlCommand("""
                SELECT
                    (SELECT COUNT(*)::int FROM kb_collections),
                    (SELECT COUNT(*)::int FROM kb_documents),
                    (SELECT COUNT(*)::int FROM kb_chunks);
                """, conn);

            await using var reader = await countCmd.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            var colCount = reader.GetInt32(0);
            var docCount = reader.GetInt32(1);
            var chunkCount = reader.GetInt32(2);

            var dbaSql = _hasPgVector
                ? null
                : $"psql -U postgres -d {_databaseName} -c \"CREATE EXTENSION IF NOT EXISTS vector;\"";

            return new AgentVectorStoreStatus(
                IsConfigured: true,
                IsConnected: true,
                IsPhysicallyIsolated: true,
                Host: _host,
                DatabaseName: _databaseName,
                HasPgVectorExtension: _hasPgVector,
                HasPgTrgmExtension: _hasPgTrgm,
                VectorEngineMode: _hasPgVector ? VectorEngineModes.PgVectorHnsw : VectorEngineModes.SimdFloat4Array,
                DbaEnablePgVectorSql: dbaSql,
                CollectionCount: colCount,
                DocumentCount: docCount,
                ChunkCount: chunkCount,
                ErrorCode: null,
                ErrorMessage: null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogVectorStoreStatusFailed(logger, ex);
            return new AgentVectorStoreStatus(
                IsConfigured: true,
                IsConnected: false,
                IsPhysicallyIsolated: true,
                Host: vectorBuilder?.Host,
                DatabaseName: vectorBuilder?.Database,
                HasPgVectorExtension: false,
                HasPgTrgmExtension: false,
                VectorEngineMode: VectorEngineModes.Unconfigured,
                DbaEnablePgVectorSql: null,
                CollectionCount: 0,
                DocumentCount: 0,
                ChunkCount: 0,
                ErrorCode: "AGENT_KB_VECTOR_DB_CONNECT_FAILED",
                ErrorMessage: $"无法连接独立向量数据库：{ex.Message}");
        }
    }

    public async Task<IReadOnlyList<VectorKnowledgeCollectionRecord>> ListCollectionsAsync(bool onlyEnabled, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        var sql = onlyEnabled
            ? "SELECT id, slug, name, description, embedding_provider_id, embedding_model, vector_dimensions, chunk_size, chunk_overlap, required_permission, document_count, chunk_count, is_enabled, created_at_utc, updated_at_utc FROM kb_collections WHERE is_enabled = true ORDER BY name ASC;"
            : "SELECT id, slug, name, description, embedding_provider_id, embedding_model, vector_dimensions, chunk_size, chunk_overlap, required_permission, document_count, chunk_count, is_enabled, created_at_utc, updated_at_utc FROM kb_collections ORDER BY name ASC;";

        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<VectorKnowledgeCollectionRecord>();
        while (await reader.ReadAsync(ct))
        {
            list.Add(ReadCollection(reader));
        }

        return list;
    }

    public async Task<VectorKnowledgeCollectionRecord?> GetCollectionByIdAsync(Guid id, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, slug, name, description, embedding_provider_id, embedding_model, vector_dimensions, chunk_size, chunk_overlap, required_permission, document_count, chunk_count, is_enabled, created_at_utc, updated_at_utc FROM kb_collections WHERE id = @id;",
            conn);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadCollection(reader) : null;
    }

    public async Task<VectorKnowledgeCollectionRecord?> GetCollectionBySlugAsync(string slug, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, slug, name, description, embedding_provider_id, embedding_model, vector_dimensions, chunk_size, chunk_overlap, required_permission, document_count, chunk_count, is_enabled, created_at_utc, updated_at_utc FROM kb_collections WHERE slug = @slug;",
            conn);
        cmd.Parameters.AddWithValue("slug", slug);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadCollection(reader) : null;
    }

    public async Task<VectorKnowledgeCollectionRecord> CreateCollectionAsync(VectorKnowledgeCollectionRecord collection, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO kb_collections (
                id, slug, name, description, embedding_provider_id, embedding_model,
                vector_dimensions, chunk_size, chunk_overlap, required_permission,
                document_count, chunk_count, is_enabled, created_at_utc, updated_at_utc
            ) VALUES (
                @id, @slug, @name, @description, @providerId, @model,
                @dims, @chunkSize, @chunkOverlap, @perm,
                0, 0, @enabled, @createdAt, @updatedAt
            );
            """, conn);

        cmd.Parameters.AddWithValue("id", collection.Id);
        cmd.Parameters.AddWithValue("slug", collection.Slug);
        cmd.Parameters.AddWithValue("name", collection.Name);
        cmd.Parameters.AddWithValue("description", collection.Description);
        cmd.Parameters.AddWithValue("providerId", (object?)collection.EmbeddingProviderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("model", collection.EmbeddingModel);
        cmd.Parameters.AddWithValue("dims", collection.VectorDimensions);
        cmd.Parameters.AddWithValue("chunkSize", collection.ChunkSize);
        cmd.Parameters.AddWithValue("chunkOverlap", collection.ChunkOverlap);
        cmd.Parameters.AddWithValue("perm", (object?)collection.RequiredPermission ?? DBNull.Value);
        cmd.Parameters.AddWithValue("enabled", collection.IsEnabled);
        cmd.Parameters.AddWithValue("createdAt", collection.CreatedAtUtc);
        cmd.Parameters.AddWithValue("updatedAt", collection.UpdatedAtUtc);

        await cmd.ExecuteNonQueryAsync(ct);
        return collection;
    }

    public async Task<VectorKnowledgeCollectionRecord> UpdateCollectionAsync(VectorKnowledgeCollectionRecord collection, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE kb_collections
            SET name = @name,
                description = @description,
                embedding_provider_id = @providerId,
                embedding_model = @model,
                vector_dimensions = @dims,
                chunk_size = @chunkSize,
                chunk_overlap = @chunkOverlap,
                required_permission = @perm,
                is_enabled = @enabled,
                updated_at_utc = @updatedAt
            WHERE id = @id;
            """, conn);

        cmd.Parameters.AddWithValue("id", collection.Id);
        cmd.Parameters.AddWithValue("name", collection.Name);
        cmd.Parameters.AddWithValue("description", collection.Description);
        cmd.Parameters.AddWithValue("providerId", (object?)collection.EmbeddingProviderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("model", collection.EmbeddingModel);
        cmd.Parameters.AddWithValue("dims", collection.VectorDimensions);
        cmd.Parameters.AddWithValue("chunkSize", collection.ChunkSize);
        cmd.Parameters.AddWithValue("chunkOverlap", collection.ChunkOverlap);
        cmd.Parameters.AddWithValue("perm", (object?)collection.RequiredPermission ?? DBNull.Value);
        cmd.Parameters.AddWithValue("enabled", collection.IsEnabled);
        cmd.Parameters.AddWithValue("updatedAt", collection.UpdatedAtUtc);

        await cmd.ExecuteNonQueryAsync(ct);
        return (await GetCollectionByIdAsync(collection.Id, ct))!;
    }

    public async Task DeleteCollectionAsync(Guid id, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("DELETE FROM kb_collections WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<VectorKnowledgeDocumentRecord>> ListDocumentsAsync(Guid collectionId, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, collection_id, title, source_type, source_uri, content_hash, status, chunk_count, error_message, created_at_utc, updated_at_utc FROM kb_documents WHERE collection_id = @cid ORDER BY updated_at_utc DESC;",
            conn);
        cmd.Parameters.AddWithValue("cid", collectionId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<VectorKnowledgeDocumentRecord>();
        while (await reader.ReadAsync(ct))
        {
            list.Add(ReadDocument(reader));
        }

        return list;
    }

    public async Task<VectorKnowledgeDocumentRecord?> GetDocumentAsync(Guid documentId, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, collection_id, title, source_type, source_uri, content_hash, status, chunk_count, error_message, created_at_utc, updated_at_utc FROM kb_documents WHERE id = @id;",
            conn);
        cmd.Parameters.AddWithValue("id", documentId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadDocument(reader) : null;
    }

    public async Task<IReadOnlyList<VectorKnowledgeChunkRecord>> ListDocumentChunksAsync(Guid documentId, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, collection_id, document_id, chunk_index, content, token_count, metadata_json, embedding_values FROM kb_chunks WHERE document_id = @did ORDER BY chunk_index ASC;",
            conn);
        cmd.Parameters.AddWithValue("did", documentId);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<VectorKnowledgeChunkRecord>();
        while (await reader.ReadAsync(ct))
        {
            list.Add(new VectorKnowledgeChunkRecord(
                Id: reader.GetGuid(0),
                CollectionId: reader.GetGuid(1),
                DocumentId: reader.GetGuid(2),
                ChunkIndex: reader.GetInt32(3),
                Content: reader.GetString(4),
                TokenCount: reader.GetInt32(5),
                MetadataJson: reader.GetString(6),
                EmbeddingValues: reader.IsDBNull(7) ? null : reader.GetFieldValue<float[]>(7)));
        }

        return list;
    }

    public async Task<VectorKnowledgeDocumentRecord> UpsertDocumentWithChunksAsync(
        VectorKnowledgeDocumentRecord document,
        IReadOnlyList<VectorKnowledgeChunkRecord> chunks,
        CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        Guid targetDocId = document.Id;
        if (!string.IsNullOrWhiteSpace(document.SourceUri))
        {
            await using var findCmd = new NpgsqlCommand(
                "SELECT id FROM kb_documents WHERE collection_id = @cid AND source_uri = @uri LIMIT 1;",
                conn,
                tx);
            findCmd.Parameters.AddWithValue("cid", document.CollectionId);
            findCmd.Parameters.AddWithValue("uri", document.SourceUri);
            var existingObj = await findCmd.ExecuteScalarAsync(ct);
            if (existingObj is Guid existingId)
            {
                targetDocId = existingId;
                await using var clearChunksCmd = new NpgsqlCommand("DELETE FROM kb_chunks WHERE document_id = @did;", conn, tx);
                clearChunksCmd.Parameters.AddWithValue("did", targetDocId);
                await clearChunksCmd.ExecuteNonQueryAsync(ct);
            }
        }

        await using (var docCmd = new NpgsqlCommand("""
            INSERT INTO kb_documents (
                id, collection_id, title, source_type, source_uri, content_hash,
                status, chunk_count, error_message, created_at_utc, updated_at_utc
            ) VALUES (
                @id, @cid, @title, @sourceType, @sourceUri, @hash,
                @status, @chunkCount, @err, @createdAt, @updatedAt
            )
            ON CONFLICT (id) DO UPDATE SET
                title = EXCLUDED.title,
                source_type = EXCLUDED.source_type,
                content_hash = EXCLUDED.content_hash,
                status = EXCLUDED.status,
                chunk_count = EXCLUDED.chunk_count,
                error_message = EXCLUDED.error_message,
                updated_at_utc = EXCLUDED.updated_at_utc;
            """, conn, tx))
        {
            docCmd.Parameters.AddWithValue("id", targetDocId);
            docCmd.Parameters.AddWithValue("cid", document.CollectionId);
            docCmd.Parameters.AddWithValue("title", document.Title);
            docCmd.Parameters.AddWithValue("sourceType", document.SourceType);
            docCmd.Parameters.AddWithValue("sourceUri", (object?)document.SourceUri ?? DBNull.Value);
            docCmd.Parameters.AddWithValue("hash", document.ContentHash);
            docCmd.Parameters.AddWithValue("status", document.Status);
            docCmd.Parameters.AddWithValue("chunkCount", chunks.Count);
            docCmd.Parameters.AddWithValue("err", (object?)document.ErrorMessage ?? DBNull.Value);
            docCmd.Parameters.AddWithValue("createdAt", document.CreatedAtUtc);
            docCmd.Parameters.AddWithValue("updatedAt", document.UpdatedAtUtc);
            await docCmd.ExecuteNonQueryAsync(ct);
        }

        var insertChunkSql = _hasPgVector
            ? """
              INSERT INTO kb_chunks (
                  id, collection_id, document_id, chunk_index, content, token_count,
                  metadata_json, embedding_values, embedding_vec
              ) VALUES (
                  @id, @cid, @did, @idx, @content, @tokens,
                  @meta::jsonb, @embArr, @embVec
              );
              """
            : """
              INSERT INTO kb_chunks (
                  id, collection_id, document_id, chunk_index, content, token_count,
                  metadata_json, embedding_values
              ) VALUES (
                  @id, @cid, @did, @idx, @content, @tokens,
                  @meta::jsonb, @embArr
              );
              """;

        foreach (var chunk in chunks)
        {
            await using var chunkCmd = new NpgsqlCommand(insertChunkSql, conn, tx);
            chunkCmd.Parameters.AddWithValue("id", chunk.Id);
            chunkCmd.Parameters.AddWithValue("cid", document.CollectionId);
            chunkCmd.Parameters.AddWithValue("did", targetDocId);
            chunkCmd.Parameters.AddWithValue("idx", chunk.ChunkIndex);
            chunkCmd.Parameters.AddWithValue("content", chunk.Content);
            chunkCmd.Parameters.AddWithValue("tokens", chunk.TokenCount);
            chunkCmd.Parameters.AddWithValue("meta", string.IsNullOrWhiteSpace(chunk.MetadataJson) ? "{}" : chunk.MetadataJson);
            if (chunk.EmbeddingValues is { Length: > 0 } emb)
            {
                chunkCmd.Parameters.Add(new NpgsqlParameter("embArr", NpgsqlDbType.Array | NpgsqlDbType.Real) { Value = emb });
                if (_hasPgVector)
                {
                    chunkCmd.Parameters.AddWithValue("embVec", new Vector(emb));
                }
            }
            else
            {
                chunkCmd.Parameters.Add(new NpgsqlParameter("embArr", NpgsqlDbType.Array | NpgsqlDbType.Real) { Value = DBNull.Value });
                if (_hasPgVector)
                {
                    chunkCmd.Parameters.AddWithValue("embVec", DBNull.Value);
                }
            }

            await chunkCmd.ExecuteNonQueryAsync(ct);
        }

        await RefreshCollectionCountsAsync(conn, tx, document.CollectionId, document.UpdatedAtUtc, ct);
        await tx.CommitAsync(ct);

        return (await GetDocumentAsync(targetDocId, ct))!;
    }

    public async Task DeleteDocumentAsync(Guid documentId, CancellationToken ct)
    {
        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        Guid? collectionId = null;
        await using (var findCmd = new NpgsqlCommand("SELECT collection_id FROM kb_documents WHERE id = @id;", conn, tx))
        {
            findCmd.Parameters.AddWithValue("id", documentId);
            var scalar = await findCmd.ExecuteScalarAsync(ct);
            if (scalar is Guid cid)
            {
                collectionId = cid;
            }
        }

        if (!collectionId.HasValue)
        {
            await tx.RollbackAsync(ct);
            return;
        }

        await using (var delCmd = new NpgsqlCommand("DELETE FROM kb_documents WHERE id = @id;", conn, tx))
        {
            delCmd.Parameters.AddWithValue("id", documentId);
            await delCmd.ExecuteNonQueryAsync(ct);
        }

        await RefreshCollectionCountsAsync(conn, tx, collectionId.Value, DateTime.UtcNow, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<VectorKnowledgeSearchHit>> HybridSearchAsync(
        IReadOnlyList<Guid> allowedCollectionIds,
        string queryText,
        float[]? queryEmbedding,
        int topK,
        CancellationToken ct)
    {
        if (allowedCollectionIds.Count == 0 || string.IsNullOrWhiteSpace(queryText))
        {
            return [];
        }

        var clampedTopK = Math.Clamp(topK, 1, 20);
        var poolSize = Math.Max(CandidatePoolLimit, clampedTopK * 3);
        var collectionIdsArray = allowedCollectionIds.Distinct().ToArray();

        var ds = await EnsureInitializedAsync(forceRefresh: false, ct);
        await using var conn = await ds.OpenConnectionAsync(ct);

        var candidates = new Dictionary<Guid, MutableSearchCandidate>();

        // 1. Vector semantic retrieval (native pgvector <=> when active, or SIMD cosine over isolated DB real[])
        if (queryEmbedding is { Length: > 0 })
        {
            var vectorRanked = _hasPgVector
                ? await QueryPgVectorSemanticCandidatesAsync(conn, collectionIdsArray, queryEmbedding, poolSize, ct)
                : await QuerySimdSemanticCandidatesAsync(conn, collectionIdsArray, queryEmbedding, poolSize, ct);

            for (var rank = 0; rank < vectorRanked.Count; rank++)
            {
                var item = vectorRanked[rank];
                if (!candidates.TryGetValue(item.ChunkId, out var existing))
                {
                    existing = item;
                    candidates[item.ChunkId] = existing;
                }

                existing.VectorRank = rank + 1;
                existing.VectorSimilarity = item.VectorSimilarity;
            }
        }

        // 2. PostgreSQL full-text (tsvector) + pg_trgm keyword retrieval
        var lexicalRanked = await QueryLexicalCandidatesAsync(conn, collectionIdsArray, queryText.Trim(), poolSize, ct);
        for (var rank = 0; rank < lexicalRanked.Count; rank++)
        {
            var item = lexicalRanked[rank];
            if (!candidates.TryGetValue(item.ChunkId, out var existing))
            {
                existing = item;
                candidates[item.ChunkId] = existing;
            }

            existing.KeywordRank = rank + 1;
            existing.KeywordScore = item.KeywordScore;
        }

        // 3. Reciprocal Rank Fusion (RRF): Score(d) = sum(1 / (60 + rank))
        return candidates.Values
            .Select(c =>
            {
                var rrf = 0.0;
                if (c.VectorRank.HasValue)
                {
                    rrf += 1.0 / (RrfK + c.VectorRank.Value);
                }

                if (c.KeywordRank.HasValue)
                {
                    rrf += 1.0 / (RrfK + c.KeywordRank.Value);
                }

                return new VectorKnowledgeSearchHit(
                    ChunkId: c.ChunkId,
                    CollectionId: c.CollectionId,
                    CollectionSlug: c.CollectionSlug,
                    CollectionName: c.CollectionName,
                    DocumentId: c.DocumentId,
                    DocumentTitle: c.DocumentTitle,
                    SourceType: c.SourceType,
                    SourceUri: c.SourceUri,
                    ChunkIndex: c.ChunkIndex,
                    Content: c.Content,
                    TokenCount: c.TokenCount,
                    VectorSimilarity: c.VectorSimilarity,
                    KeywordScore: c.KeywordScore,
                    RrfScore: Math.Round(rrf, 6));
            })
            .OrderByDescending(h => h.RrfScore)
            .ThenByDescending(h => h.VectorSimilarity ?? -1)
            .ThenByDescending(h => h.KeywordScore ?? -1)
            .Take(clampedTopK)
            .ToList();
    }

    private static async Task<List<MutableSearchCandidate>> QueryPgVectorSemanticCandidatesAsync(
        NpgsqlConnection conn,
        Guid[] collectionIds,
        float[] queryEmbedding,
        int limit,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT
                ch.id, ch.collection_id, col.slug, col.name,
                ch.document_id, doc.title, doc.source_type, doc.source_uri,
                ch.chunk_index, ch.content, ch.token_count,
                1.0 - (ch.embedding_vec <=> @qvec) AS cosine_similarity
            FROM kb_chunks ch
            INNER JOIN kb_collections col ON col.id = ch.collection_id
            INNER JOIN kb_documents doc ON doc.id = ch.document_id
            WHERE ch.collection_id = ANY(@cids)
              AND col.is_enabled = true
              AND doc.status = 'Ready'
              AND ch.embedding_vec IS NOT NULL
              AND vector_dims(ch.embedding_vec) = @qdims
            ORDER BY ch.embedding_vec <=> @qvec ASC
            LIMIT @lim;
            """, conn);

        cmd.Parameters.Add(new NpgsqlParameter("cids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = collectionIds });
        cmd.Parameters.AddWithValue("qvec", new Vector(queryEmbedding));
        cmd.Parameters.AddWithValue("qdims", queryEmbedding.Length);
        cmd.Parameters.AddWithValue("lim", limit);

        var results = new List<MutableSearchCandidate>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var sim = reader.IsDBNull(11) ? 0.0 : reader.GetDouble(11);
            results.Add(new MutableSearchCandidate
            {
                ChunkId = reader.GetGuid(0),
                CollectionId = reader.GetGuid(1),
                CollectionSlug = reader.GetString(2),
                CollectionName = reader.GetString(3),
                DocumentId = reader.GetGuid(4),
                DocumentTitle = reader.GetString(5),
                SourceType = reader.GetString(6),
                SourceUri = reader.IsDBNull(7) ? null : reader.GetString(7),
                ChunkIndex = reader.GetInt32(8),
                Content = reader.GetString(9),
                TokenCount = reader.GetInt32(10),
                VectorSimilarity = Math.Round(sim, 4)
            });
        }

        return results;
    }

    private static async Task<List<MutableSearchCandidate>> QuerySimdSemanticCandidatesAsync(
        NpgsqlConnection conn,
        Guid[] collectionIds,
        float[] queryEmbedding,
        int limit,
        CancellationToken ct)
    {
        // Phase 1: stream only chunk IDs + float4[] vectors (skip large content/metadata columns during full-collection SIMD scan)
        var topScored = new List<(Guid ChunkId, double Similarity)>();
        await using (var scanCmd = new NpgsqlCommand("""
            SELECT ch.id, ch.embedding_values
            FROM kb_chunks ch
            INNER JOIN kb_collections col ON col.id = ch.collection_id
            INNER JOIN kb_documents doc ON doc.id = ch.document_id
            WHERE ch.collection_id = ANY(@cids)
              AND col.is_enabled = true
              AND doc.status = 'Ready'
              AND ch.embedding_values IS NOT NULL
              AND cardinality(ch.embedding_values) = @qdims;
            """, conn))
        {
            scanCmd.Parameters.Add(new NpgsqlParameter("cids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = collectionIds });
            scanCmd.Parameters.AddWithValue("qdims", queryEmbedding.Length);

            await using var scanReader = await scanCmd.ExecuteReaderAsync(ct);
            while (await scanReader.ReadAsync(ct))
            {
                var values = scanReader.GetFieldValue<float[]>(1);
                if (values.Length != queryEmbedding.Length)
                {
                    continue;
                }

                var rawSim = TensorPrimitives.CosineSimilarity(queryEmbedding, values);
                var sim = float.IsFinite(rawSim) ? Math.Round((double)rawSim, 4) : 0.0;
                topScored.Add((scanReader.GetGuid(0), sim));
            }
        }

        if (topScored.Count == 0)
        {
            return [];
        }

        var winners = topScored
            .OrderByDescending(x => x.Similarity)
            .Take(limit)
            .ToList();
        var winnerSimById = winners.ToDictionary(x => x.ChunkId, x => x.Similarity);
        var winnerIds = winners.Select(x => x.ChunkId).ToArray();

        // Phase 2: fetch full text content and document metadata ONLY for the top-K winning chunk IDs
        await using var hydrateCmd = new NpgsqlCommand("""
            SELECT
                ch.id, ch.collection_id, col.slug, col.name,
                ch.document_id, doc.title, doc.source_type, doc.source_uri,
                ch.chunk_index, ch.content, ch.token_count
            FROM kb_chunks ch
            INNER JOIN kb_collections col ON col.id = ch.collection_id
            INNER JOIN kb_documents doc ON doc.id = ch.document_id
            WHERE ch.id = ANY(@ids);
            """, conn);
        hydrateCmd.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = winnerIds });

        var hydrated = new List<MutableSearchCandidate>(winnerIds.Length);
        await using var reader = await hydrateCmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkId = reader.GetGuid(0);
            hydrated.Add(new MutableSearchCandidate
            {
                ChunkId = chunkId,
                CollectionId = reader.GetGuid(1),
                CollectionSlug = reader.GetString(2),
                CollectionName = reader.GetString(3),
                DocumentId = reader.GetGuid(4),
                DocumentTitle = reader.GetString(5),
                SourceType = reader.GetString(6),
                SourceUri = reader.IsDBNull(7) ? null : reader.GetString(7),
                ChunkIndex = reader.GetInt32(8),
                Content = reader.GetString(9),
                TokenCount = reader.GetInt32(10),
                VectorSimilarity = winnerSimById.GetValueOrDefault(chunkId, 0.0)
            });
        }

        return hydrated
            .OrderByDescending(x => x.VectorSimilarity ?? -1)
            .ToList();
    }

    private async Task<List<MutableSearchCandidate>> QueryLexicalCandidatesAsync(
        NpgsqlConnection conn,
        Guid[] collectionIds,
        string queryText,
        int limit,
        CancellationToken ct)
    {
        var escapedLike = queryText
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

        var sql = _hasPgTrgm
            ? """
              SELECT
                  ch.id, ch.collection_id, col.slug, col.name,
                  ch.document_id, doc.title, doc.source_type, doc.source_uri,
                  ch.chunk_index, ch.content, ch.token_count,
                  (
                      ts_rank_cd(ch.search_vector, websearch_to_tsquery('simple', @q)) * 2.0
                      + word_similarity(@q, ch.content)
                      + CASE WHEN doc.title ILIKE ('%' || @qlike || '%') ESCAPE '\' THEN 0.5 ELSE 0.0 END
                  ) AS kw_score
              FROM kb_chunks ch
              INNER JOIN kb_collections col ON col.id = ch.collection_id
              INNER JOIN kb_documents doc ON doc.id = ch.document_id
              WHERE ch.collection_id = ANY(@cids)
                AND col.is_enabled = true
                AND doc.status = 'Ready'
                AND (
                    ch.search_vector @@ websearch_to_tsquery('simple', @q)
                    OR word_similarity(@q, ch.content) > 0.12
                    OR ch.content ILIKE ('%' || @qlike || '%') ESCAPE '\'
                    OR doc.title ILIKE ('%' || @qlike || '%') ESCAPE '\'
                )
              ORDER BY kw_score DESC
              LIMIT @lim;
              """
            : """
              SELECT
                  ch.id, ch.collection_id, col.slug, col.name,
                  ch.document_id, doc.title, doc.source_type, doc.source_uri,
                  ch.chunk_index, ch.content, ch.token_count,
                  (
                      ts_rank_cd(ch.search_vector, websearch_to_tsquery('simple', @q)) * 2.0
                      + CASE WHEN ch.content ILIKE ('%' || @qlike || '%') ESCAPE '\' THEN 0.5 ELSE 0.0 END
                      + CASE WHEN doc.title ILIKE ('%' || @qlike || '%') ESCAPE '\' THEN 0.5 ELSE 0.0 END
                  ) AS kw_score
              FROM kb_chunks ch
              INNER JOIN kb_collections col ON col.id = ch.collection_id
              INNER JOIN kb_documents doc ON doc.id = ch.document_id
              WHERE ch.collection_id = ANY(@cids)
                AND col.is_enabled = true
                AND doc.status = 'Ready'
                AND (
                    ch.search_vector @@ websearch_to_tsquery('simple', @q)
                    OR ch.content ILIKE ('%' || @qlike || '%') ESCAPE '\'
                    OR doc.title ILIKE ('%' || @qlike || '%') ESCAPE '\'
                )
              ORDER BY kw_score DESC
              LIMIT @lim;
              """;

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.Add(new NpgsqlParameter("cids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = collectionIds });
        cmd.Parameters.AddWithValue("q", queryText);
        cmd.Parameters.AddWithValue("qlike", escapedLike);
        cmd.Parameters.AddWithValue("lim", limit);

        var results = new List<MutableSearchCandidate>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var score = reader.IsDBNull(11) ? 0.0 : reader.GetDouble(11);
            results.Add(new MutableSearchCandidate
            {
                ChunkId = reader.GetGuid(0),
                CollectionId = reader.GetGuid(1),
                CollectionSlug = reader.GetString(2),
                CollectionName = reader.GetString(3),
                DocumentId = reader.GetGuid(4),
                DocumentTitle = reader.GetString(5),
                SourceType = reader.GetString(6),
                SourceUri = reader.IsDBNull(7) ? null : reader.GetString(7),
                ChunkIndex = reader.GetInt32(8),
                Content = reader.GetString(9),
                TokenCount = reader.GetInt32(10),
                KeywordScore = Math.Round(score, 4)
            });
        }

        return results;
    }

    private async Task<NpgsqlDataSource> EnsureInitializedAsync(bool forceRefresh, CancellationToken ct)
    {
        if (_initialized && !forceRefresh && _dataSource is not null)
        {
            return _dataSource;
        }

        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized && !forceRefresh && _dataSource is not null)
            {
                return _dataSource;
            }

            var rawVectorConn = configuration.GetConnectionString("AgentVectorDb");
            if (string.IsNullOrWhiteSpace(rawVectorConn))
            {
                throw new InvalidOperationException("ConnectionStrings:AgentVectorDb is not configured.");
            }

            if (!ValidatePhysicalIsolation(rawVectorConn, configuration.GetConnectionString("DefaultConnection"), out var vectorBuilder, out var isolationError)
                || vectorBuilder is null)
            {
                throw new InvalidOperationException(isolationError);
            }

            _host = vectorBuilder.Host;
            _databaseName = vectorBuilder.Database;

            if (environment.IsDevelopment())
            {
                await EnsureDatabaseExistsInDevelopmentAsync(vectorBuilder, ct);
            }

            bool hasPgVector;
            bool hasPgTrgm;
            await using (var bootstrapConn = new NpgsqlConnection(vectorBuilder.ConnectionString))
            {
                await bootstrapConn.OpenAsync(ct);
                hasPgTrgm = await TryEnableExtensionAsync(bootstrapConn, "pg_trgm", ct);
                hasPgVector = await TryEnableExtensionAsync(bootstrapConn, "vector", ct);
                await EnsureSchemaAsync(bootstrapConn, hasPgVector, hasPgTrgm, ct);
            }

            var oldDataSource = _dataSource;
            var dsBuilder = new NpgsqlDataSourceBuilder(vectorBuilder.ConnectionString);
            if (hasPgVector)
            {
                dsBuilder.UseVector();
            }

            _dataSource = dsBuilder.Build();
            _hasPgVector = hasPgVector;
            _hasPgTrgm = hasPgTrgm;
            _initialized = true;

            if (oldDataSource is not null)
            {
                await oldDataSource.DisposeAsync();
            }

            return _dataSource;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public static bool ValidatePhysicalIsolation(
        string vectorConnectionString,
        string? mainConnectionString,
        out NpgsqlConnectionStringBuilder? vectorBuilder,
        out string? errorMessage)
    {
        vectorBuilder = null;
        errorMessage = null;

        try
        {
            vectorBuilder = new NpgsqlConnectionStringBuilder(vectorConnectionString);
        }
        catch (Exception ex)
        {
            errorMessage = $"AgentVectorDb 连接串格式无效：{ex.Message}";
            return false;
        }

        if (string.IsNullOrWhiteSpace(vectorBuilder.Database))
        {
            errorMessage = "AgentVectorDb 连接串必须显式指定独立的 Database 名称。";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(mainConnectionString))
        {
            var mainBuilder = new NpgsqlConnectionStringBuilder(mainConnectionString);
            var sameHost = string.Equals(vectorBuilder.Host ?? "localhost", mainBuilder.Host ?? "localhost", StringComparison.OrdinalIgnoreCase);
            var samePort = vectorBuilder.Port == mainBuilder.Port;
            var sameDb = string.Equals(vectorBuilder.Database, mainBuilder.Database, StringComparison.OrdinalIgnoreCase);
            if (sameHost && samePort && sameDb)
            {
                errorMessage = $"独立向量数据库（AgentVectorDb: {vectorBuilder.Database}）严禁与框架主业务库共用同一数据库实例，请配置独立的 Database 名称。";
                return false;
            }
        }

        return true;
    }

    private async Task EnsureDatabaseExistsInDevelopmentAsync(NpgsqlConnectionStringBuilder targetBuilder, CancellationToken ct)
    {
        var dbName = targetBuilder.Database!;
        if (!SafePgIdentifierRegex().IsMatch(dbName))
        {
            return;
        }

        var adminBuilder = new NpgsqlConnectionStringBuilder(targetBuilder.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };

        await using var adminConn = new NpgsqlConnection(adminBuilder.ConnectionString);
        await adminConn.OpenAsync(ct);

        await using var checkCmd = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @dbName);", adminConn);
        checkCmd.Parameters.AddWithValue("dbName", dbName);
        var exists = (bool)(await checkCmd.ExecuteScalarAsync(ct) ?? false);
        if (exists)
        {
            return;
        }

        await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\";", adminConn);
        await createCmd.ExecuteNonQueryAsync(ct);
        LogVectorDatabaseCreated(logger, dbName);
    }

    private static async Task<bool> TryEnableExtensionAsync(NpgsqlConnection conn, string extensionName, CancellationToken ct)
    {
        await using (var checkCmd = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_extension WHERE extname = @ext);", conn))
        {
            checkCmd.Parameters.AddWithValue("ext", extensionName);
            if ((bool)(await checkCmd.ExecuteScalarAsync(ct) ?? false))
            {
                return true;
            }
        }

        try
        {
            await using var createCmd = new NpgsqlCommand($"CREATE EXTENSION IF NOT EXISTS \"{extensionName}\";", conn);
            await createCmd.ExecuteNonQueryAsync(ct);
            await conn.ReloadTypesAsync(ct);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState is "42501" or "0A000" or "58P01")
        {
            return false;
        }
    }

    private static async Task EnsureSchemaAsync(NpgsqlConnection conn, bool hasPgVector, bool hasPgTrgm, CancellationToken ct)
    {
        await using (var cmd = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS kb_collections (
                id uuid PRIMARY KEY,
                slug varchar(64) NOT NULL UNIQUE,
                name varchar(120) NOT NULL UNIQUE,
                description varchar(500) NOT NULL,
                embedding_provider_id uuid NULL,
                embedding_model varchar(128) NOT NULL,
                vector_dimensions integer NOT NULL,
                chunk_size integer NOT NULL,
                chunk_overlap integer NOT NULL,
                required_permission varchar(100) NULL,
                document_count integer NOT NULL DEFAULT 0,
                chunk_count integer NOT NULL DEFAULT 0,
                is_enabled boolean NOT NULL DEFAULT true,
                created_at_utc timestamptz NOT NULL,
                updated_at_utc timestamptz NOT NULL
            );

            CREATE TABLE IF NOT EXISTS kb_documents (
                id uuid PRIMARY KEY,
                collection_id uuid NOT NULL REFERENCES kb_collections(id) ON DELETE CASCADE,
                title varchar(240) NOT NULL,
                source_type varchar(32) NOT NULL,
                source_uri varchar(500) NULL,
                content_hash varchar(64) NOT NULL,
                status varchar(24) NOT NULL,
                chunk_count integer NOT NULL DEFAULT 0,
                error_message varchar(1000) NULL,
                created_at_utc timestamptz NOT NULL,
                updated_at_utc timestamptz NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_kb_documents_collection ON kb_documents (collection_id, updated_at_utc DESC);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_kb_documents_collection_source ON kb_documents (collection_id, source_uri) WHERE source_uri IS NOT NULL;

            CREATE TABLE IF NOT EXISTS kb_chunks (
                id uuid PRIMARY KEY,
                collection_id uuid NOT NULL REFERENCES kb_collections(id) ON DELETE CASCADE,
                document_id uuid NOT NULL REFERENCES kb_documents(id) ON DELETE CASCADE,
                chunk_index integer NOT NULL,
                content text NOT NULL,
                token_count integer NOT NULL,
                metadata_json jsonb NOT NULL DEFAULT '{}'::jsonb,
                embedding_values real[] NULL,
                search_vector tsvector GENERATED ALWAYS AS (to_tsvector('simple', coalesce(content, ''))) STORED
            );

            CREATE INDEX IF NOT EXISTS ix_kb_chunks_collection ON kb_chunks (collection_id, document_id, chunk_index);
            CREATE INDEX IF NOT EXISTS ix_kb_chunks_tsv ON kb_chunks USING GIN (search_vector);
            """, conn))
        {
            await cmd.ExecuteNonQueryAsync(ct);
        }

        if (hasPgTrgm)
        {
            await using var trgmCmd = new NpgsqlCommand(
                "CREATE INDEX IF NOT EXISTS ix_kb_chunks_trgm ON kb_chunks USING GIN (content gin_trgm_ops);",
                conn);
            await trgmCmd.ExecuteNonQueryAsync(ct);
        }

        if (hasPgVector)
        {
            await using var vecCmd = new NpgsqlCommand("""
                ALTER TABLE kb_chunks ADD COLUMN IF NOT EXISTS embedding_vec vector NULL;
                UPDATE kb_chunks SET embedding_vec = embedding_values::vector WHERE embedding_vec IS NULL AND embedding_values IS NOT NULL;
                CREATE INDEX IF NOT EXISTS ix_kb_chunks_hnsw_768 ON kb_chunks USING hnsw ((embedding_vec::vector(768)) vector_cosine_ops) WHERE vector_dims(embedding_vec) = 768;
                CREATE INDEX IF NOT EXISTS ix_kb_chunks_hnsw_1024 ON kb_chunks USING hnsw ((embedding_vec::vector(1024)) vector_cosine_ops) WHERE vector_dims(embedding_vec) = 1024;
                CREATE INDEX IF NOT EXISTS ix_kb_chunks_hnsw_1536 ON kb_chunks USING hnsw ((embedding_vec::vector(1536)) vector_cosine_ops) WHERE vector_dims(embedding_vec) = 1536;
                """, conn);
            await vecCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task RefreshCollectionCountsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid collectionId,
        DateTime updatedAtUtc,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            UPDATE kb_collections
            SET document_count = (SELECT COUNT(*)::int FROM kb_documents WHERE collection_id = @cid),
                chunk_count = (SELECT COUNT(*)::int FROM kb_chunks WHERE collection_id = @cid),
                updated_at_utc = @updatedAt
            WHERE id = @cid;
            """, conn, tx);
        cmd.Parameters.AddWithValue("cid", collectionId);
        cmd.Parameters.AddWithValue("updatedAt", updatedAtUtc);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static VectorKnowledgeCollectionRecord ReadCollection(NpgsqlDataReader r) => new(
        Id: r.GetGuid(0),
        Slug: r.GetString(1),
        Name: r.GetString(2),
        Description: r.GetString(3),
        EmbeddingProviderId: r.IsDBNull(4) ? null : r.GetGuid(4),
        EmbeddingModel: r.GetString(5),
        VectorDimensions: r.GetInt32(6),
        ChunkSize: r.GetInt32(7),
        ChunkOverlap: r.GetInt32(8),
        RequiredPermission: r.IsDBNull(9) ? null : r.GetString(9),
        DocumentCount: r.GetInt32(10),
        ChunkCount: r.GetInt32(11),
        IsEnabled: r.GetBoolean(12),
        CreatedAtUtc: r.GetFieldValue<DateTime>(13),
        UpdatedAtUtc: r.GetFieldValue<DateTime>(14));

    private static VectorKnowledgeDocumentRecord ReadDocument(NpgsqlDataReader r) => new(
        Id: r.GetGuid(0),
        CollectionId: r.GetGuid(1),
        Title: r.GetString(2),
        SourceType: r.GetString(3),
        SourceUri: r.IsDBNull(4) ? null : r.GetString(4),
        ContentHash: r.GetString(5),
        Status: r.GetString(6),
        ChunkCount: r.GetInt32(7),
        ErrorMessage: r.IsDBNull(8) ? null : r.GetString(8),
        CreatedAtUtc: r.GetFieldValue<DateTime>(9),
        UpdatedAtUtc: r.GetFieldValue<DateTime>(10));

    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }

        _initLock.Dispose();
    }

    private sealed class MutableSearchCandidate
    {
        public Guid ChunkId { get; init; }
        public Guid CollectionId { get; init; }
        public string CollectionSlug { get; init; } = string.Empty;
        public string CollectionName { get; init; } = string.Empty;
        public Guid DocumentId { get; init; }
        public string DocumentTitle { get; init; } = string.Empty;
        public string SourceType { get; init; } = string.Empty;
        public string? SourceUri { get; init; }
        public int ChunkIndex { get; init; }
        public string Content { get; init; } = string.Empty;
        public int TokenCount { get; init; }
        public int? VectorRank { get; set; }
        public double? VectorSimilarity { get; set; }
        public int? KeywordRank { get; set; }
        public double? KeywordScore { get; set; }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created isolated agent vector PostgreSQL database '{DatabaseName}'.")]
    private static partial void LogVectorDatabaseCreated(ILogger logger, string databaseName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to query isolated agent vector PostgreSQL database status.")]
    private static partial void LogVectorStoreStatusFailed(ILogger logger, Exception ex);
}

/// <summary>
/// Deterministic isolated in-memory vector knowledge store used by unit tests (SIMD cosine + keyword RRF).
/// </summary>
public sealed class InMemoryVectorKnowledgeStore : IAgentVectorKnowledgeStore
{
    private const int RrfK = 60;
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, VectorKnowledgeCollectionRecord> _collections = [];
    private readonly Dictionary<Guid, VectorKnowledgeDocumentRecord> _documents = [];
    private readonly Dictionary<Guid, VectorKnowledgeChunkRecord> _chunks = [];

    public Task<AgentVectorStoreStatus> GetStatusAsync(bool forceRefresh, CancellationToken ct)
    {
        lock (_sync)
        {
            return Task.FromResult(new AgentVectorStoreStatus(
                IsConfigured: true,
                IsConnected: true,
                IsPhysicallyIsolated: true,
                Host: "in-memory",
                DatabaseName: "enterprise_admin_vectors_mem",
                HasPgVectorExtension: false,
                HasPgTrgmExtension: true,
                VectorEngineMode: VectorEngineModes.InMemory,
                DbaEnablePgVectorSql: null,
                CollectionCount: _collections.Count,
                DocumentCount: _documents.Count,
                ChunkCount: _chunks.Count,
                ErrorCode: null,
                ErrorMessage: null));
        }
    }

    public Task<IReadOnlyList<VectorKnowledgeCollectionRecord>> ListCollectionsAsync(bool onlyEnabled, CancellationToken ct)
    {
        lock (_sync)
        {
            var rows = _collections.Values
                .Where(c => !onlyEnabled || c.IsEnabled)
                .OrderBy(c => c.Name, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult<IReadOnlyList<VectorKnowledgeCollectionRecord>>(rows);
        }
    }

    public Task<VectorKnowledgeCollectionRecord?> GetCollectionByIdAsync(Guid id, CancellationToken ct)
    {
        lock (_sync)
        {
            return Task.FromResult(_collections.GetValueOrDefault(id));
        }
    }

    public Task<VectorKnowledgeCollectionRecord?> GetCollectionBySlugAsync(string slug, CancellationToken ct)
    {
        lock (_sync)
        {
            var found = _collections.Values.FirstOrDefault(c => string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(found);
        }
    }

    public Task<VectorKnowledgeCollectionRecord> CreateCollectionAsync(VectorKnowledgeCollectionRecord collection, CancellationToken ct)
    {
        lock (_sync)
        {
            _collections[collection.Id] = collection;
            return Task.FromResult(collection);
        }
    }

    public Task<VectorKnowledgeCollectionRecord> UpdateCollectionAsync(VectorKnowledgeCollectionRecord collection, CancellationToken ct)
    {
        lock (_sync)
        {
            var docCount = _documents.Values.Count(d => d.CollectionId == collection.Id);
            var chunkCount = _chunks.Values.Count(ch => ch.CollectionId == collection.Id);
            var updated = collection with { DocumentCount = docCount, ChunkCount = chunkCount };
            _collections[collection.Id] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task DeleteCollectionAsync(Guid id, CancellationToken ct)
    {
        lock (_sync)
        {
            _collections.Remove(id);
            foreach (var docId in _documents.Values.Where(d => d.CollectionId == id).Select(d => d.Id).ToList())
            {
                _documents.Remove(docId);
            }

            foreach (var chunkId in _chunks.Values.Where(c => c.CollectionId == id).Select(c => c.Id).ToList())
            {
                _chunks.Remove(chunkId);
            }

            return Task.CompletedTask;
        }
    }

    public Task<IReadOnlyList<VectorKnowledgeDocumentRecord>> ListDocumentsAsync(Guid collectionId, CancellationToken ct)
    {
        lock (_sync)
        {
            var rows = _documents.Values
                .Where(d => d.CollectionId == collectionId)
                .OrderByDescending(d => d.UpdatedAtUtc)
                .ToList();
            return Task.FromResult<IReadOnlyList<VectorKnowledgeDocumentRecord>>(rows);
        }
    }

    public Task<VectorKnowledgeDocumentRecord?> GetDocumentAsync(Guid documentId, CancellationToken ct)
    {
        lock (_sync)
        {
            return Task.FromResult(_documents.GetValueOrDefault(documentId));
        }
    }

    public Task<IReadOnlyList<VectorKnowledgeChunkRecord>> ListDocumentChunksAsync(Guid documentId, CancellationToken ct)
    {
        lock (_sync)
        {
            var rows = _chunks.Values
                .Where(c => c.DocumentId == documentId)
                .OrderBy(c => c.ChunkIndex)
                .ToList();
            return Task.FromResult<IReadOnlyList<VectorKnowledgeChunkRecord>>(rows);
        }
    }

    public Task<VectorKnowledgeDocumentRecord> UpsertDocumentWithChunksAsync(
        VectorKnowledgeDocumentRecord document,
        IReadOnlyList<VectorKnowledgeChunkRecord> chunks,
        CancellationToken ct)
    {
        lock (_sync)
        {
            var targetId = document.Id;
            if (!string.IsNullOrWhiteSpace(document.SourceUri))
            {
                var existing = _documents.Values.FirstOrDefault(d =>
                    d.CollectionId == document.CollectionId
                    && string.Equals(d.SourceUri, document.SourceUri, StringComparison.Ordinal));
                if (existing is not null)
                {
                    targetId = existing.Id;
                    foreach (var cid in _chunks.Values.Where(c => c.DocumentId == targetId).Select(c => c.Id).ToList())
                    {
                        _chunks.Remove(cid);
                    }
                }
            }

            var storedDoc = document with { Id = targetId, ChunkCount = chunks.Count };
            _documents[targetId] = storedDoc;
            foreach (var ch in chunks)
            {
                _chunks[ch.Id] = ch with { DocumentId = targetId };
            }

            RefreshCountsLocked(document.CollectionId, document.UpdatedAtUtc);
            return Task.FromResult(storedDoc);
        }
    }

    public Task DeleteDocumentAsync(Guid documentId, CancellationToken ct)
    {
        lock (_sync)
        {
            if (_documents.Remove(documentId, out var doc))
            {
                foreach (var cid in _chunks.Values.Where(c => c.DocumentId == documentId).Select(c => c.Id).ToList())
                {
                    _chunks.Remove(cid);
                }

                RefreshCountsLocked(doc.CollectionId, DateTime.UtcNow);
            }

            return Task.CompletedTask;
        }
    }

    public Task<IReadOnlyList<VectorKnowledgeSearchHit>> HybridSearchAsync(
        IReadOnlyList<Guid> allowedCollectionIds,
        string queryText,
        float[]? queryEmbedding,
        int topK,
        CancellationToken ct)
    {
        if (allowedCollectionIds.Count == 0 || string.IsNullOrWhiteSpace(queryText))
        {
            return Task.FromResult<IReadOnlyList<VectorKnowledgeSearchHit>>([]);
        }

        lock (_sync)
        {
            var allowedSet = allowedCollectionIds.ToHashSet();
            var pool = _chunks.Values
                .Where(ch => allowedSet.Contains(ch.CollectionId)
                    && _collections.TryGetValue(ch.CollectionId, out var col) && col.IsEnabled
                    && _documents.TryGetValue(ch.DocumentId, out var doc) && doc.Status == "Ready")
                .ToList();

            var vectorRanks = new Dictionary<Guid, (int Rank, double Sim)>();
            if (queryEmbedding is { Length: > 0 })
            {
                var vecOrdered = pool
                    .Where(ch => ch.EmbeddingValues is not null && ch.EmbeddingValues.Length == queryEmbedding.Length)
                    .Select(ch =>
                    {
                        var sim = TensorPrimitives.CosineSimilarity(queryEmbedding, ch.EmbeddingValues!);
                        return (ch.Id, Sim: float.IsFinite(sim) ? (double)sim : 0.0);
                    })
                    .OrderByDescending(x => x.Sim)
                    .Take(20)
                    .ToList();

                for (var i = 0; i < vecOrdered.Count; i++)
                {
                    vectorRanks[vecOrdered[i].Id] = (i + 1, Math.Round(vecOrdered[i].Sim, 4));
                }
            }

            var terms = queryText
                .Split([' ', '\t', '\r', '\n', ',', '.', ';', ':', '，', '。', '、', '/', '-', '_'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => t.Length >= 2)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (terms.Count == 0)
            {
                terms.Add(queryText.Trim());
            }

            var kwRanks = new Dictionary<Guid, (int Rank, double Score)>();
            var kwOrdered = pool
                .Select(ch =>
                {
                    var doc = _documents[ch.DocumentId];
                    var score = 0.0;
                    if (ch.Content.Contains(queryText.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        score += 2.0;
                    }

                    if (doc.Title.Contains(queryText.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        score += 1.0;
                    }

                    foreach (var term in terms)
                    {
                        if (ch.Content.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            score += 1.0;
                        }

                        if (doc.Title.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            score += 0.5;
                        }
                    }

                    return (ch.Id, Score: score);
                })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .Take(20)
                .ToList();

            for (var i = 0; i < kwOrdered.Count; i++)
            {
                kwRanks[kwOrdered[i].Id] = (i + 1, Math.Round(kwOrdered[i].Score, 4));
            }

            var candidateIds = vectorRanks.Keys.Union(kwRanks.Keys).ToList();
            var hits = candidateIds
                .Select(id =>
                {
                    var ch = _chunks[id];
                    var col = _collections[ch.CollectionId];
                    var doc = _documents[ch.DocumentId];
                    var rrf = 0.0;
                    double? vecSim = null;
                    double? kwScore = null;
                    if (vectorRanks.TryGetValue(id, out var vr))
                    {
                        rrf += 1.0 / (RrfK + vr.Rank);
                        vecSim = vr.Sim;
                    }

                    if (kwRanks.TryGetValue(id, out var kr))
                    {
                        rrf += 1.0 / (RrfK + kr.Rank);
                        kwScore = kr.Score;
                    }

                    return new VectorKnowledgeSearchHit(
                        ChunkId: ch.Id,
                        CollectionId: col.Id,
                        CollectionSlug: col.Slug,
                        CollectionName: col.Name,
                        DocumentId: doc.Id,
                        DocumentTitle: doc.Title,
                        SourceType: doc.SourceType,
                        SourceUri: doc.SourceUri,
                        ChunkIndex: ch.ChunkIndex,
                        Content: ch.Content,
                        TokenCount: ch.TokenCount,
                        VectorSimilarity: vecSim,
                        KeywordScore: kwScore,
                        RrfScore: Math.Round(rrf, 6));
                })
                .OrderByDescending(h => h.RrfScore)
                .ThenByDescending(h => h.VectorSimilarity ?? -1)
                .Take(Math.Clamp(topK, 1, 20))
                .ToList();

            return Task.FromResult<IReadOnlyList<VectorKnowledgeSearchHit>>(hits);
        }
    }

    private void RefreshCountsLocked(Guid collectionId, DateTime updatedAtUtc)
    {
        if (_collections.TryGetValue(collectionId, out var col))
        {
            _collections[collectionId] = col with
            {
                DocumentCount = _documents.Values.Count(d => d.CollectionId == collectionId),
                ChunkCount = _chunks.Values.Count(c => c.CollectionId == collectionId),
                UpdatedAtUtc = updatedAtUtc
            };
        }
    }
}
