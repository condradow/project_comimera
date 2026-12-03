using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using WebFormular.Classes;
using WebFormular.Classes.Elements;

namespace WebFormular.Data;

// ------------------------------------------------------------
// Zentrale Datenbankklasse für Dokumente, Vorlagen und deren Elemente.
// Arbeitet direkt mit den App-Klassen DocumentBase und ElementBase:
//   - dbo.Documents / dbo.Templates       <-> DocumentBase
//   - dbo.Elements  / dbo.TemplateElements <-> ElementBase (als JSON in JSONData)
//
// Die Elemente werden über ElementJson serialisiert. Der Klassenname steht als
// "ElementType" im JSON, damit beim Lesen wieder die richtige Klasse
// (z. B. TeachingAbsenceReason) entsteht. Neue ElementBase-Klassen funktionieren
// automatisch (öffentlich, nicht abstrakt, parameterloser Konstruktor).
//
// Zeiten werden in UTC gespeichert und mit DateTimeKind.Utc gelesen
// (für die Anzeige: .ToLocalTime()).
//
// Registrierung (Program.cs):
//   builder.Services.AddScoped(_ => new WebFormularDatabase(connectionString));
// ------------------------------------------------------------
public sealed class WebFormularDatabase : SqlRepositoryBase
{
    // Tabellen- und Spaltennamen nur aus diesen festen Werten, alle Daten laufen über Parameter
    private sealed record Tables(string Form, string Elements, string ParentColumn);

    private static readonly Tables DocumentTables = new("Documents", "Elements", "DocumentId");
    private static readonly Tables TemplateTables = new("Templates", "TemplateElements", "TemplateId");

    private const string FormColumns =
        "Id, CreatedOn, CreatedBy, ModifiedOn, ModifiedBy, InUntis, ApprovedBySubstitu, ApprovedByPrincipal, Title, Description";

    // FormColumns + Benutzernamen zu CreatedBy/ModifiedBy (NULL, wenn dort keine bekannte Benutzer-Id steht)
    private static string SelectColumns(Tables t) => $@"{FormColumns},
    (SELECT u.Username FROM dbo.Users u WHERE u.Id = TRY_CONVERT(UNIQUEIDENTIFIER, {t.Form}.CreatedBy)),
    (SELECT u.Username FROM dbo.Users u WHERE u.Id = TRY_CONVERT(UNIQUEIDENTIFIER, {t.Form}.ModifiedBy))";

    private const string SearchWhere =
        @"(@Pattern IS NULL OR Title LIKE @Pattern ESCAPE '\' OR Description LIKE @Pattern ESCAPE '\')";

    public WebFormularDatabase(string connectionString) : base(connectionString) { }

    // ========================================================
    // Dokumente
    // ========================================================

    /// <summary>Lädt ein Dokument inklusive aller Elemente. null, wenn es nicht existiert.</summary>
    public Task<DocumentBase?> GetDocumentAsync(Guid id, CancellationToken ct = default) =>
        GetFormAsync(DocumentTables, id, ct);

    /// <summary>Liste der Dokumente (neueste Änderung zuerst), optional mit Suche in Title/Description.</summary>
    public Task<List<DocumentBase>> GetDocumentsAsync(
        string? search = null, bool includeElements = true, int skip = 0, int take = 100, CancellationToken ct = default) =>
        GetFormsAsync(DocumentTables, search, includeElements, skip, take, ct);

    /// <summary>Alle Dokumente, die ein Benutzer angelegt hat (CreatedBy).</summary>
    public Task<List<DocumentBase>> GetDocumentsByCreatorAsync(
        string createdBy, bool includeElements = true, CancellationToken ct = default) =>
        GetFormsByCreatorAsync(DocumentTables, createdBy, includeElements, ct);

    /// <summary>
    /// Zahlen für die Startseite: Approved/Open/Drafts nur für Dokumente des Benutzers, Pending über alle Dokumente.
    /// Die Status-Regeln müssen zu DocumentBase.GetDocumentStatus passen.
    /// </summary>
    public async Task<DocumentStatusCounts> GetStatusCountsAsync(Guid userId, CancellationToken ct = default)
    {
        // OPENJSON statt JSON_VALUE, da JSON_VALUE bei Werten über 4000 Zeichen (Unterschriften) NULL liefert
        const string sql = @"
SELECT
    COUNT(CASE WHEN d.CreatedBy = @UserId AND s.Status = 2 THEN 1 END),
    COUNT(CASE WHEN d.CreatedBy = @UserId AND s.Status = 1 THEN 1 END),
    COUNT(CASE WHEN d.CreatedBy = @UserId AND s.Status = 0 THEN 1 END),
    COUNT(CASE WHEN s.Status = 1 THEN 1 END)
FROM dbo.Documents d
OUTER APPLY (
    SELECT TOP 1 e.JSONData
    FROM dbo.Elements e
    WHERE e.DocumentId = d.Id AND JSON_VALUE(e.JSONData, '$.ElementType') = 'FinalSigningElement'
    ORDER BY e.CreatedOn, e.Id
) f
OUTER APPLY OPENJSON(f.JSONData) WITH (
    SignaturePetitioner NVARCHAR(MAX),
    SignatureDepartmentHead NVARCHAR(MAX),
    SignaturePrincipal NVARCHAR(MAX)
) j
CROSS APPLY (
    SELECT CASE
        WHEN ISNULL(j.SignaturePetitioner, '') = '' THEN 0
        WHEN ISNULL(j.SignatureDepartmentHead, '') = '' OR ISNULL(j.SignaturePrincipal, '') = '' THEN 1
        ELSE 2
    END AS Status
) s;";

        await using var con = await OpenAsync(ct);
        await using var cmd = new SqlCommand(sql, con);
        cmd.Parameters.Add(Text("@UserId", 100, userId.ToString()));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new DocumentStatusCounts(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
    }

    /// <summary>Legt ein Dokument samt Elementen in einer Transaktion an und gibt die Id zurück.</summary>
    public Task<Guid> CreateDocumentAsync(DocumentBase document, string user, CancellationToken ct = default) =>
        CreateFormAsync(DocumentTables, document, user, ct);

    /// <summary>
    /// Speichert das ganze Dokument in einer Transaktion: Kopfdaten (inkl. Status-Flags) und Elemente.
    /// Elemente mit bekannter Id werden aktualisiert, neue (Id leer) angelegt, entfernte gelöscht.
    /// false, wenn das Dokument nicht existiert.
    /// </summary>
    public Task<bool> UpdateDocumentAsync(DocumentBase document, string user, CancellationToken ct = default) =>
        UpdateFormAsync(DocumentTables, document, user, ct);

    /// <summary>Löscht das Dokument samt Elementen.</summary>
    public Task<bool> DeleteDocumentAsync(Guid id, CancellationToken ct = default) =>
        DeleteFormAsync(DocumentTables, id, ct);

    /// <summary>
    /// Erzeugt ein neues Dokument als Kopie einer Vorlage (Kopfdaten + alle Elemente).
    /// Status-Flags starten mit false. null, wenn die Vorlage nicht existiert.
    /// </summary>
    public async Task<Guid?> CreateDocumentFromTemplateAsync(Guid templateId, string user, CancellationToken ct = default)
    {
        var template = await GetTemplateAsync(templateId, ct);
        if (template is null)
            return null;

        var document = new DocumentBase
        {
            Title = template.Title,
            Description = template.Description,
            Elements = template.Elements
        };

        // Neue Zeilen in dbo.Elements anlegen, nicht die Template-Ids übernehmen
        foreach (var element in document.Elements)
            element.Id = Guid.Empty;

        return await CreateDocumentAsync(document, user, ct);
    }

    public Task<bool> SetInUntisAsync(Guid documentId, bool value, string user, CancellationToken ct = default) =>
        SetFlagAsync("InUntis", documentId, value, user, ct);

    public Task<bool> SetApprovedBySubstituteAsync(Guid documentId, bool value, string user, CancellationToken ct = default) =>
        SetFlagAsync("ApprovedBySubstitu", documentId, value, user, ct);

    public Task<bool> SetApprovedByPrincipalAsync(Guid documentId, bool value, string user, CancellationToken ct = default) =>
        SetFlagAsync("ApprovedByPrincipal", documentId, value, user, ct);

    // ========================================================
    // Vorlagen (Templates)
    // ========================================================

    public Task<DocumentBase?> GetTemplateAsync(Guid id, CancellationToken ct = default) =>
        GetFormAsync(TemplateTables, id, ct);

    public Task<List<DocumentBase>> GetTemplatesAsync(
        string? search = null, bool includeElements = true, int skip = 0, int take = 100, CancellationToken ct = default) =>
        GetFormsAsync(TemplateTables, search, includeElements, skip, take, ct);

    public Task<Guid> CreateTemplateAsync(DocumentBase template, string user, CancellationToken ct = default) =>
        CreateFormAsync(TemplateTables, template, user, ct);

    public Task<bool> UpdateTemplateAsync(DocumentBase template, string user, CancellationToken ct = default) =>
        UpdateFormAsync(TemplateTables, template, user, ct);

    public Task<bool> DeleteTemplateAsync(Guid id, CancellationToken ct = default) =>
        DeleteFormAsync(TemplateTables, id, ct);

    // ========================================================
    // Einzelne Elemente eines Dokuments
    // ========================================================

    public Task<ElementBase?> GetElementAsync(Guid elementId, CancellationToken ct = default) =>
        GetSingleElementAsync(DocumentTables, elementId, ct);

    /// <summary>Alle Elemente eines Dokuments in gespeicherter Reihenfolge.</summary>
    public Task<List<ElementBase>> GetElementsAsync(Guid documentId, CancellationToken ct = default) =>
        LoadElementsAsync(DocumentTables, documentId, ct);

    /// <summary>Nur Elemente eines bestimmten Typs, z. B. GetElementsOfTypeAsync&lt;FinalSigningElement&gt;(id).</summary>
    public async Task<List<T>> GetElementsOfTypeAsync<T>(Guid documentId, CancellationToken ct = default) where T : ElementBase =>
        (await GetElementsAsync(documentId, ct)).OfType<T>().ToList();

    /// <summary>Hängt ein Element an das Dokument an und gibt die neue Element-Id zurück.</summary>
    public Task<Guid> AddElementAsync(Guid documentId, ElementBase element, string user, CancellationToken ct = default) =>
        AddSingleElementAsync(DocumentTables, documentId, element, user, ct);

    /// <summary>Speichert ein einzelnes Element (anhand element.Id).</summary>
    public Task<bool> UpdateElementAsync(ElementBase element, string user, CancellationToken ct = default) =>
        UpdateSingleElementAsync(DocumentTables, element, user, ct);

    public Task<bool> DeleteElementAsync(Guid elementId, CancellationToken ct = default) =>
        DeleteSingleElementAsync(DocumentTables, elementId, ct);

    // ========================================================
    // Einzelne Elemente einer Vorlage
    // ========================================================

    public Task<ElementBase?> GetTemplateElementAsync(Guid elementId, CancellationToken ct = default) =>
        GetSingleElementAsync(TemplateTables, elementId, ct);

    public Task<List<ElementBase>> GetTemplateElementsAsync(Guid templateId, CancellationToken ct = default) =>
        LoadElementsAsync(TemplateTables, templateId, ct);

    public Task<Guid> AddTemplateElementAsync(Guid templateId, ElementBase element, string user, CancellationToken ct = default) =>
        AddSingleElementAsync(TemplateTables, templateId, element, user, ct);

    public Task<bool> UpdateTemplateElementAsync(ElementBase element, string user, CancellationToken ct = default) =>
        UpdateSingleElementAsync(TemplateTables, element, user, ct);

    public Task<bool> DeleteTemplateElementAsync(Guid elementId, CancellationToken ct = default) =>
        DeleteSingleElementAsync(TemplateTables, elementId, ct);

    // ========================================================
    // JSON (falls ein Element ohne Datenbank umgewandelt werden soll)
    // ========================================================

    /// <summary>Element -> JSON (mit "ElementType").</summary>
    public static string SerializeElement(ElementBase element) => ElementJson.Serialize(element);

    /// <summary>JSON -> Element der richtigen Klasse.</summary>
    public static ElementBase DeserializeElement(string json) => ElementJson.Deserialize(json);

    // ========================================================
    // Intern: Kopfdaten
    // ========================================================

    private async Task<DocumentBase?> GetFormAsync(Tables t, Guid id, CancellationToken ct)
    {
        await using var con = await OpenAsync(ct);

        DocumentBase? form;
        await using (var cmd = new SqlCommand($"SELECT {SelectColumns(t)} FROM dbo.{t.Form} WHERE Id = @Id;", con))
        {
            cmd.Parameters.Add(Guidp("@Id", id));
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            form = await reader.ReadAsync(ct) ? ReadForm(reader) : null;
        }

        if (form is not null)
            await AttachElementsAsync(con, t, [form], ct);

        return form;
    }

    private async Task<List<DocumentBase>> GetFormsAsync(
        Tables t, string? search, bool includeElements, int skip, int take, CancellationToken ct)
    {
        var sql = $@"
SELECT {SelectColumns(t)}
FROM dbo.{t.Form}
WHERE {SearchWhere}
ORDER BY ModifiedOn DESC, Title, Id
OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;";

        await using var con = await OpenAsync(ct);
        var forms = new List<DocumentBase>();

        await using (var cmd = new SqlCommand(sql, con))
        {
            cmd.Parameters.Add(LongText("@Pattern", BuildPattern(search)));
            cmd.Parameters.Add("@Skip", SqlDbType.Int).Value = Math.Max(0, skip);
            cmd.Parameters.Add("@Take", SqlDbType.Int).Value = Math.Clamp(take, 1, 1000);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                forms.Add(ReadForm(reader));
        }

        if (includeElements)
            await AttachElementsAsync(con, t, forms, ct);

        return forms;
    }

    private async Task<List<DocumentBase>> GetFormsByCreatorAsync(
        Tables t, string createdBy, bool includeElements, CancellationToken ct)
    {
        await using var con = await OpenAsync(ct);
        var forms = new List<DocumentBase>();

        await using (var cmd = new SqlCommand(
            $"SELECT {SelectColumns(t)} FROM dbo.{t.Form} WHERE CreatedBy = @CreatedBy ORDER BY ModifiedOn DESC, Title, Id;", con))
        {
            cmd.Parameters.Add(Text("@CreatedBy", 100, createdBy));
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                forms.Add(ReadForm(reader));
        }

        if (includeElements)
            await AttachElementsAsync(con, t, forms, ct);

        return forms;
    }

    private async Task<Guid> CreateFormAsync(Tables t, DocumentBase form, string user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        var now = DateTime.UtcNow;

        // Immer neue Ids vergeben, das Formular kann aus einer Vorlage stammen
        form.Id = Guid.NewGuid();
        foreach (var element in form.Elements)
            element.Id = Guid.Empty;

        form.CreatedOn = form.ModifiedOn = now;
        form.CreatedBy = form.ModifiedBy = user;

        await using var con = await OpenAsync(ct);
        await using var tx = (SqlTransaction)await con.BeginTransactionAsync(ct);

        await using (var cmd = new SqlCommand($@"
INSERT INTO dbo.{t.Form} ({FormColumns})
VALUES (@Id, @CreatedOn, @CreatedBy, @ModifiedOn, @ModifiedBy, @InUntis, @ApprovedBySubstitu, @ApprovedByPrincipal, @Title, @Description);",
            con, tx))
        {
            cmd.Parameters.AddRange(FormParameters(form));
            cmd.Parameters.Add(Date("@CreatedOn", form.CreatedOn));
            cmd.Parameters.Add(Text("@CreatedBy", 100, form.CreatedBy));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        for (var i = 0; i < form.Elements.Count; i++)
            await InsertElementAsync(con, tx, t, form, form.Elements[i], user, now.AddMilliseconds(i * 10), ct);

        await tx.CommitAsync(ct);
        return form.Id;
    }

    private async Task<bool> UpdateFormAsync(Tables t, DocumentBase form, string user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentException.ThrowIfNullOrWhiteSpace(user);

        var now = DateTime.UtcNow;
        form.ModifiedOn = now;
        form.ModifiedBy = user;

        await using var con = await OpenAsync(ct);
        await using var tx = (SqlTransaction)await con.BeginTransactionAsync(ct);

        // 1) Kopfdaten
        await using (var cmd = new SqlCommand($@"
UPDATE dbo.{t.Form}
SET ModifiedOn = @ModifiedOn, ModifiedBy = @ModifiedBy,
    InUntis = @InUntis, ApprovedBySubstitu = @ApprovedBySubstitu, ApprovedByPrincipal = @ApprovedByPrincipal,
    Title = @Title, Description = @Description
WHERE Id = @Id;", con, tx))
        {
            cmd.Parameters.AddRange(FormParameters(form));
            if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }

        // 2) Vorhandene Element-Ids des Dokuments in gespeicherter Reihenfolge
        var existing = new List<Guid>();
        await using (var cmd = new SqlCommand(
            $"SELECT Id FROM dbo.{t.Elements} WHERE {t.ParentColumn} = @ParentId ORDER BY CreatedOn, Id;", con, tx))
        {
            cmd.Parameters.Add(Guidp("@ParentId", form.Id));
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                existing.Add(reader.GetGuid(0));
        }

        // 3) Entfernte Elemente löschen
        var keep = form.Elements.Where(e => e.Id != Guid.Empty).Select(e => e.Id).ToHashSet();
        foreach (var removedId in existing.Where(id => !keep.Contains(id)))
        {
            await using var cmd = new SqlCommand($"DELETE FROM dbo.{t.Elements} WHERE Id = @Id;", con, tx);
            cmd.Parameters.Add(Guidp("@Id", removedId));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Die Sortierung läuft über CreatedOn: nur neu schreiben, wenn sich die Reihenfolge geändert hat
        // (verschoben oder neues Element nicht am Ende eingefügt)
        var kept = existing.Where(keep.Contains).ToList();
        var orderChanged = !form.Elements.Take(kept.Count).Select(e => e.Id).SequenceEqual(kept);

        // 4) Vorhandene aktualisieren, neue anlegen
        for (var i = 0; i < form.Elements.Count; i++)
        {
            var element = form.Elements[i];
            if (existing.Contains(element.Id))
            {
                element.Document = form;
                element.DocumentId = form.Id;

                await using var cmd = new SqlCommand($@"
UPDATE dbo.{t.Elements}
SET JSONData = @Json, ModifiedOn = @On, ModifiedBy = @By, CreatedOn = ISNULL(@CreatedOn, CreatedOn)
WHERE Id = @Id;", con, tx);
                cmd.Parameters.Add(Guidp("@Id", element.Id));
                cmd.Parameters.Add(Date("@CreatedOn", orderChanged ? now.AddMilliseconds(i * 10) : null));
                cmd.Parameters.Add(LongText("@Json", ElementJson.Serialize(element)));
                cmd.Parameters.Add(Date("@On", now));
                cmd.Parameters.Add(Text("@By", 100, user));
                await cmd.ExecuteNonQueryAsync(ct);
            }
            else
            {
                await InsertElementAsync(con, tx, t, form, element, user, now.AddMilliseconds(i * 10), ct);
            }
        }

        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<bool> DeleteFormAsync(Tables t, Guid id, CancellationToken ct)
    {
        // Die Fremdschlüssel haben kein ON DELETE CASCADE, daher erst die Elemente löschen
        var result = await ScalarAsync($@"
SET XACT_ABORT ON;
BEGIN TRAN;
DELETE FROM dbo.{t.Elements} WHERE {t.ParentColumn} = @Id;
DELETE FROM dbo.{t.Form} WHERE Id = @Id;
DECLARE @Deleted INT = @@ROWCOUNT;
COMMIT;
SELECT @Deleted;",
            ct, Guidp("@Id", id));

        return Convert.ToInt32(result) > 0;
    }

    private async Task<bool> SetFlagAsync(string column, Guid documentId, bool value, string user, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);

        // column stammt nur aus den festen Strings der Set…Async-Methoden
        var rows = await ExecuteAsync($@"
UPDATE dbo.{DocumentTables.Form}
SET {column} = @Value, ModifiedOn = @On, ModifiedBy = @By
WHERE Id = @Id;",
            ct,
            Guidp("@Id", documentId),
            Flag("@Value", value),
            Date("@On", DateTime.UtcNow),
            Text("@By", 100, user));

        return rows > 0;
    }

    // ========================================================
    // Intern: Elemente
    // ========================================================

    private async Task<ElementBase?> GetSingleElementAsync(Tables t, Guid elementId, CancellationToken ct)
    {
        await using var con = await OpenAsync(ct);
        await using var cmd = new SqlCommand(
            $"SELECT Id, {t.ParentColumn}, JSONData FROM dbo.{t.Elements} WHERE Id = @Id;", con);
        cmd.Parameters.Add(Guidp("@Id", elementId));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadElement(reader) : null;
    }

    private async Task<List<ElementBase>> LoadElementsAsync(Tables t, Guid parentId, CancellationToken ct)
    {
        await using var con = await OpenAsync(ct);
        await using var cmd = new SqlCommand($@"
SELECT Id, {t.ParentColumn}, JSONData
FROM dbo.{t.Elements}
WHERE {t.ParentColumn} = @ParentId
ORDER BY CreatedOn, Id;", con);
        cmd.Parameters.Add(Guidp("@ParentId", parentId));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ElementBase>();
        while (await reader.ReadAsync(ct))
            list.Add(ReadElement(reader));
        return list;
    }

    private async Task<Guid> AddSingleElementAsync(
        Tables t, Guid parentId, ElementBase element, string user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrWhiteSpace(user);

        if (element.Id == Guid.Empty)
            element.Id = Guid.NewGuid();
        element.DocumentId = parentId;

        // Hinter das letzte vorhandene Element sortieren (Sortierung läuft über CreatedOn)
        var result = await ScalarAsync($@"
DECLARE @On DATETIME = (SELECT MAX(CreatedOn) FROM dbo.{t.Elements} WHERE {t.ParentColumn} = @ParentId);
SET @On = CASE WHEN @On IS NULL OR @On < @Now THEN @Now ELSE DATEADD(MILLISECOND, 10, @On) END;

INSERT INTO dbo.{t.Elements} (Id, {t.ParentColumn}, JSONData, CreatedOn, CreatedBy, ModifiedOn, ModifiedBy)
SELECT @Id, @ParentId, @Json, @On, @By, @On, @By
WHERE EXISTS (SELECT 1 FROM dbo.{t.Form} WHERE Id = @ParentId);

SELECT @@ROWCOUNT;",
            ct,
            Guidp("@Id", element.Id),
            Guidp("@ParentId", parentId),
            LongText("@Json", ElementJson.Serialize(element)),
            Date("@Now", DateTime.UtcNow),
            Text("@By", 100, user));

        if (Convert.ToInt32(result) == 0)
            throw new InvalidOperationException($"{t.Form}-Eintrag {parentId} existiert nicht.");

        return element.Id;
    }

    private async Task<bool> UpdateSingleElementAsync(Tables t, ElementBase element, string user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrWhiteSpace(user);

        if (element.Id == Guid.Empty)
            throw new InvalidOperationException("Das Element wurde noch nicht gespeichert (Id ist leer).");

        var rows = await ExecuteAsync($@"
UPDATE dbo.{t.Elements}
SET JSONData = @Json, ModifiedOn = @On, ModifiedBy = @By
WHERE Id = @Id;",
            ct,
            Guidp("@Id", element.Id),
            LongText("@Json", ElementJson.Serialize(element)),
            Date("@On", DateTime.UtcNow),
            Text("@By", 100, user));

        return rows > 0;
    }

    private async Task<bool> DeleteSingleElementAsync(Tables t, Guid elementId, CancellationToken ct) =>
        await ExecuteAsync($"DELETE FROM dbo.{t.Elements} WHERE Id = @Id;", ct, Guidp("@Id", elementId)) > 0;

    private static async Task InsertElementAsync(
        SqlConnection con, SqlTransaction tx, Tables t, DocumentBase form, ElementBase element,
        string user, DateTime createdOn, CancellationToken ct)
    {
        if (element.Id == Guid.Empty)
            element.Id = Guid.NewGuid();
        element.Document = form;
        element.DocumentId = form.Id;

        await using var cmd = new SqlCommand($@"
INSERT INTO dbo.{t.Elements} (Id, {t.ParentColumn}, JSONData, CreatedOn, CreatedBy, ModifiedOn, ModifiedBy)
VALUES (@Id, @ParentId, @Json, @On, @By, @On, @By);", con, tx);
        cmd.Parameters.Add(Guidp("@Id", element.Id));
        cmd.Parameters.Add(Guidp("@ParentId", form.Id));
        cmd.Parameters.Add(LongText("@Json", ElementJson.Serialize(element)));
        cmd.Parameters.Add(Date("@On", createdOn));
        cmd.Parameters.Add(Text("@By", 100, user));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Lädt die Elemente aller übergebenen Formulare mit einer Abfrage und hängt sie an.</summary>
    private static async Task AttachElementsAsync(
        SqlConnection con, Tables t, List<DocumentBase> forms, CancellationToken ct)
    {
        if (forms.Count == 0)
            return;

        var byId = forms.ToDictionary(f => f.Id);

        // Ids als Tabelle über OPENJSON übergeben (ein Parameter, beliebig viele Ids)
        await using var cmd = new SqlCommand($@"
SELECT e.Id, e.{t.ParentColumn}, e.JSONData
FROM dbo.{t.Elements} e
JOIN OPENJSON(@Ids) WITH (Id UNIQUEIDENTIFIER '$') ids ON ids.Id = e.{t.ParentColumn}
ORDER BY e.CreatedOn, e.Id;", con);
        cmd.Parameters.Add(LongText("@Ids", JsonSerializer.Serialize(byId.Keys)));

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var element = ReadElement(reader);
            if (byId.TryGetValue(element.DocumentId, out var form))
            {
                element.Document = form;
                form.Elements.Add(element);
            }
        }
    }

    // Spalten: Id, ParentId, JSONData
    private static ElementBase ReadElement(SqlDataReader r)
    {
        var id = r.GetGuid(0);
        var json = ReadString(r, 2);

        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException($"Element {id} hat kein JSONData.");

        ElementBase element;
        try
        {
            element = ElementJson.Deserialize(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Element {id} kann nicht gelesen werden: {ex.Message}", ex);
        }

        element.Id = id;
        element.DocumentId = ReadGuid(r, 1) ?? Guid.Empty;
        return element;
    }

    // ========================================================
    // Intern: Mapping DocumentBase <-> Tabelle
    // ========================================================

    // Reihenfolge muss zu SelectColumns passen
    private static DocumentBase ReadForm(SqlDataReader r) => new()
    {
        Id = r.GetGuid(0),
        CreatedOn = AsUtc(ReadDate(r, 1)),
        CreatedBy = ReadString(r, 2) ?? string.Empty,
        ModifiedOn = AsUtc(ReadDate(r, 3)),
        ModifiedBy = ReadString(r, 4) ?? string.Empty,
        IsInUntis = ReadBool(r, 5) ?? false,
        ApprovedBySubstitue = ReadBool(r, 6) ?? false,
        ApprovedByPrincipal = ReadBool(r, 7) ?? false,
        Title = ReadString(r, 8) ?? string.Empty,
        Description = ReadString(r, 9) ?? string.Empty,
        CreatedByName = ReadString(r, 10) ?? ReadString(r, 2) ?? string.Empty,
        ModifiedByName = ReadString(r, 11) ?? ReadString(r, 4) ?? string.Empty
    };

    // Gemeinsame Parameter für INSERT und UPDATE (ohne CreatedOn/CreatedBy)
    private static SqlParameter[] FormParameters(DocumentBase form) =>
    [
        Guidp("@Id", form.Id),
        Date("@ModifiedOn", form.ModifiedOn),
        Text("@ModifiedBy", 100, form.ModifiedBy),
        Flag("@InUntis", form.IsInUntis),
        Flag("@ApprovedBySubstitu", form.ApprovedBySubstitue),
        Flag("@ApprovedByPrincipal", form.ApprovedByPrincipal),
        Text("@Title", 200, form.Title),
        Text("@Description", 200, form.Description)
    ];

    private static DateTime AsUtc(DateTime? value) =>
        value is null ? default : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

    private static string? BuildPattern(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return null;

        var escaped = search.Trim()
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_")
            .Replace("[", "\\[");
        return $"%{escaped}%";
    }
}
