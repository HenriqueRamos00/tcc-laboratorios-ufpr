using System.Data.Common;
using System.Text.Json;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Portal.Adapters.AutoLab;
using Portal.Adapters.CompanyRecords;
using Portal.Adapters.LabResults;
using Portal.Adapters.Pipeline;
using Portal.Adapters.ReportDocuments;

namespace Portal.Tests.AutoLab;

internal sealed class AutoLabTestDatabase : IDisposable
{
    private const string ConnectionString = "Data Source=:memory:;Pooling=False";

    private const string Schema = """
        CREATE TABLE dbo.vwDadosEnsaios (
            Identificacao TEXT COLLATE Latin1_General_CI_AS NULL,
            ProtocoloLactec TEXT COLLATE Latin1_General_CI_AS NULL,
            NumSerie TEXT COLLATE Latin1_General_CI_AS NULL,
            Name TEXT NULL,
            Resultado TEXT NULL,
            EmpresaTrafo TEXT COLLATE Latin1_General_CI_AS NULL,
            DataEmissao TEXT NULL,
            DataFinalAnalise TEXT NULL);

        CREATE TABLE dbo.Equipamentos (
            NumSerie TEXT COLLATE Latin1_General_CI_AS NULL,
            Tag TEXT COLLATE Latin1_General_CI_AS NULL,
            AnoFabricacao TEXT NULL,
            Potencia TEXT NULL,
            Tensao TEXT NULL,
            Fabricante TEXT NULL,
            VolumeOleo TEXT NULL,
            UnidadePotencia TEXT NULL,
            TipoDeOleo TEXT NULL,
            TipoEquipamento TEXT NULL);

        CREATE TABLE dbo.SituaProcess (
            OrcamentoCRM TEXT COLLATE Latin1_General_CI_AS NULL,
            Recebido INTEGER NULL,
            Protocolado INTEGER NULL,
            SituacaoEnsaios INTEGER NULL,
            SolicitacaoRelatorio INTEGER NOT NULL);

        CREATE TABLE dbo.RelatorioEmissao (
            Oid TEXT NOT NULL PRIMARY KEY,
            Identificacao TEXT COLLATE Latin1_General_CI_AS NULL,
            PdfAssinado TEXT NULL,
            PdfLiberado BLOB NULL,
            GCRecord INTEGER NULL,
            Revisao INTEGER NULL,
            RelatorioEnsaioSubstituto TEXT NULL,
            DataEmissao TEXT NULL,
            DataPublicacao TEXT NULL,
            TituloRelatorio TEXT NULL,
            ObjetivoRelatorio TEXT NULL,
            Conclusao TEXT NULL,
            Observacoes TEXT NULL,
            Solicitacao TEXT NULL,
            OptimisticLockField INTEGER NULL);

        CREATE TABLE dbo.vwRelatoriosEnsaios (
            NumeroSolicitacao TEXT NULL,
            Oid TEXT NOT NULL,
            OrcamentoCRM TEXT COLLATE Latin1_General_CI_AS NULL,
            IDAmostra TEXT NULL,
            Nome TEXT NULL,
            PdfAssinado TEXT NULL,
            ClienteSolicitante TEXT COLLATE Latin1_General_CI_AS NULL,
            Identificacao TEXT COLLATE Latin1_General_CI_AS NULL,
            DataFinalProgramadaCliente TEXT NULL,
            SituacaoRelatorio TEXT NULL,
            DataEmissao TEXT NULL,
            DataPublicacao TEXT NULL,
            DiasIntervalo INTEGER NULL);

        CREATE TABLE dbo.dCliente (
            Oid TEXT NOT NULL,
            Sigla TEXT NULL,
            Nome TEXT NULL,
            RazaoSocial TEXT NULL,
            Cnpj_Cpf TEXT NULL);

        CREATE TABLE dbo.Cliente (
            Oid TEXT NOT NULL PRIMARY KEY,
            cli_cadastronacional_a TEXT COLLATE Latin1_General_CI_AS NULL,
            GCRecord INTEGER NULL);

        CREATE TABLE dbo.SolicitacaoServico (
            Oid TEXT NOT NULL PRIMARY KEY,
            NumeroSolicitacao TEXT COLLATE Latin1_General_CI_AS NULL,
            OrcamentoCRM TEXT COLLATE Latin1_General_CI_AS NULL,
            Cliente TEXT NULL,
            GCRecord INTEGER NULL);

        CREATE TABLE dbo.ProtocoloAmostra (
            Oid TEXT NOT NULL PRIMARY KEY,
            Identificacao TEXT COLLATE Latin1_General_CI_AS NULL,
            GCRecord INTEGER NULL);

        CREATE TABLE dbo.AmostraObjeto (
            Oid TEXT NOT NULL PRIMARY KEY,
            ProtocoloAmostra TEXT NULL,
            SolicitacaoServico TEXT NULL,
            GCRecord INTEGER NULL);

        CREATE TABLE dbo.FileData (
            Oid TEXT NOT NULL PRIMARY KEY,
            size INTEGER NULL,
            FileName TEXT NULL,
            Content BLOB NULL,
            OptimisticLockField INTEGER NULL,
            GCRecord INTEGER NULL);
        """;

    private static readonly string[] BinaryColumns = ["Content", "PdfLiberado"];

    private readonly string _attachment =
        $"ATTACH DATABASE 'file:autolab-{Guid.NewGuid():N}?mode=memory&cache=shared' AS dbo";

    private readonly SqliteConnection _connection;
    private volatile bool _disposed;
    private readonly Dictionary<string, Guid> _clients = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Company, string QuoteCode), Guid> _requests = [];
    private readonly HashSet<(string Protocol, string Company)> _linkedProtocols = [];

    public AutoLabTestDatabase()
    {
        _connection = new SqliteConnection(ConnectionString);
        _connection.Open();
        Prepare(_connection);

        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
    }

    public List<string> Commands { get; } = [];

    public static AutoLabTestDatabase WithSample()
    {
        AutoLabTestDatabase database = new();
        database.LoadSample();
        return database;
    }

    public void LoadSample()
    {
        using JsonDocument sample = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "AutoLab", "autolab-sample.json")));

        foreach (JsonProperty table in sample.RootElement.EnumerateObject())
        {
            foreach (JsonElement row in table.Value.EnumerateArray())
            {
                Insert(table.Name, [.. row.EnumerateObject()
                    .Select(column => (column.Name, ValueOf(column)))]);
            }
        }
    }

    public AutoLabDbContext NewContext()
    {
        DbContextOptionsBuilder<AutoLabDbContext> options = new();
        Configure(options);

        return new AutoLabDbContext(options.Options);
    }

    public void Configure(DbContextOptionsBuilder options)
    {
        options
            .UseSqlite(ConnectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(new PreparedConnections(Prepare), new CommandRecorder(Commands));
    }

    public AutoLabCompanyRecordsSource CompanyRecords(AutoLabDbContext context, AutoLabQueryLimits? limits = null)
    {
        return new AutoLabCompanyRecordsSource(context, limits ?? new AutoLabQueryLimits());
    }

    public AutoLabLabTestRepository LabTests(AutoLabDbContext? context = null, AutoLabQueryLimits? limits = null)
    {
        context ??= NewContext();
        limits ??= new AutoLabQueryLimits();

        return new AutoLabLabTestRepository(context, CompanyRecords(context, limits), limits);
    }

    public AutoLabReportIssueRepository ReportIssues(
        AutoLabDbContext? context = null,
        AutoLabQueryLimits? limits = null,
        IMemoryCache? findings = null,
        ILogger<AutoLabReportIssueRepository>? logger = null)
    {
        context ??= NewContext();
        limits ??= new AutoLabQueryLimits();

        return new AutoLabReportIssueRepository(
            context,
            CompanyRecords(context, limits),
            limits,
            findings ?? new MemoryCache(new MemoryCacheOptions()),
            logger ?? NullLogger<AutoLabReportIssueRepository>.Instance);
    }

    public AutoLabSituaProcessRepository Progress(AutoLabDbContext? context = null, AutoLabQueryLimits? limits = null)
    {
        context ??= NewContext();
        limits ??= new AutoLabQueryLimits();

        return new AutoLabSituaProcessRepository(context, CompanyRecords(context, limits), limits);
    }

    public Guid AddClient(string? storedCnpj, int? deleted = null)
    {
        Guid oid = Guid.NewGuid();

        Insert(
            "dbo.Cliente",
            ("Oid", Text(oid)),
            ("cli_cadastronacional_a", storedCnpj),
            ("GCRecord", deleted));

        return oid;
    }

    public Guid AddRequest(Guid? client, string? number = "SOL-0001", string? quoteCode = null, int? deleted = null)
    {
        Guid oid = Guid.NewGuid();

        Insert(
            "dbo.SolicitacaoServico",
            ("Oid", Text(oid)),
            ("NumeroSolicitacao", number),
            ("OrcamentoCRM", quoteCode),
            ("Cliente", client is null ? null : Text(client.Value)),
            ("GCRecord", deleted));

        return oid;
    }

    public void AddSample(Guid? request, string? protocol, int? sampleDeleted = null, int? protocolDeleted = null)
    {
        Guid protocolOid = Guid.NewGuid();

        Insert(
            "dbo.ProtocoloAmostra",
            ("Oid", Text(protocolOid)),
            ("Identificacao", protocol),
            ("GCRecord", protocolDeleted));

        Insert(
            "dbo.AmostraObjeto",
            ("Oid", Text(Guid.NewGuid())),
            ("ProtocoloAmostra", Text(protocolOid)),
            ("SolicitacaoServico", request is null ? null : Text(request.Value)),
            ("GCRecord", sampleDeleted));
    }

    public Guid ClientOf(string company)
    {
        if (_clients.TryGetValue(company, out Guid known)) return known;

        Guid oid = AddClient(TestCompanies.Masked(TestCompanies.CnpjOf(company)));
        _clients[company] = oid;

        return oid;
    }

    public Guid RequestOf(string company, string? quoteCode = null)
    {
        (string, string) key = (company, quoteCode ?? string.Empty);

        if (_requests.TryGetValue(key, out Guid known)) return known;

        Guid oid = AddRequest(ClientOf(company), $"SOL-{_requests.Count + 1:0000}", quoteCode);
        _requests[key] = oid;

        return oid;
    }

    public void AddUnlinkedTestRow(
        string protocol,
        string? serialNumber,
        string company,
        DateTime analysisEnd,
        string identification = "LACTEC-00001/2026",
        string name = "Hidrogênio",
        string? result = "60",
        DateTime? issued = null)
    {
        Insert(
            "dbo.vwDadosEnsaios",
            ("Identificacao", identification),
            ("ProtocoloLactec", protocol),
            ("NumSerie", serialNumber),
            ("Name", name),
            ("Resultado", result),
            ("EmpresaTrafo", company),
            ("DataEmissao", issued ?? analysisEnd.AddDays(1)),
            ("DataFinalAnalise", analysisEnd));
    }

    public void AddTestRow(
        string protocol,
        string? serialNumber,
        string company,
        DateTime analysisEnd,
        string identification = "LACTEC-00001/2026",
        string name = "Hidrogênio",
        string? result = "60",
        DateTime? issued = null)
    {
        AddUnlinkedTestRow(protocol, serialNumber, company, analysisEnd, identification, name, result, issued);

        if (_linkedProtocols.Add((protocol, company))) AddSample(RequestOf(company), protocol);
    }

    public void AddEquipment(string? serialNumber, string? tag, string? voltage, string? manufacturer = "FABRICANTE")
    {
        Insert(
            "dbo.Equipamentos",
            ("NumSerie", serialNumber),
            ("Tag", tag),
            ("AnoFabricacao", "2001"),
            ("Potencia", "50"),
            ("Tensao", voltage),
            ("Fabricante", manufacturer),
            ("VolumeOleo", "1000"),
            ("UnidadePotencia", "MVA"),
            ("TipoDeOleo", "Óleo Mineral Isolante"),
            ("TipoEquipamento", "TRANSFORMADOR"));
    }

    public void AddSituaProcess(
        string? quoteCode,
        bool? received,
        bool? registered,
        int? tests,
        int report,
        string? company = TestCompanies.Energy)
    {
        if (company is not null && quoteCode is not null) RequestOf(company, quoteCode);

        Insert(
            "dbo.SituaProcess",
            ("OrcamentoCRM", quoteCode),
            ("Recebido", received),
            ("Protocolado", registered),
            ("SituacaoEnsaios", tests),
            ("SolicitacaoRelatorio", report));
    }

    public Guid AddReportIssue(
        string identification,
        Guid? signedPdf,
        int? revision = 0,
        int? deleted = null,
        Guid? replacedBy = null,
        DateTime? published = null,
        string? company = TestCompanies.Energy,
        string? quoteCode = null,
        bool listed = false,
        string? laboratory = "Óleos",
        string? situation = "Publicado")
    {
        Guid oid = Guid.NewGuid();
        Guid? request = company is null ? null : RequestOf(company, quoteCode);

        if (listed)
            Insert(
                "dbo.vwRelatoriosEnsaios",
                ("NumeroSolicitacao", "SOL-0001"),
                ("Oid", Text(oid)),
                ("OrcamentoCRM", quoteCode),
                ("IDAmostra", "AM-0001"),
                ("Nome", laboratory),
                ("PdfAssinado", signedPdf is null ? null : Text(signedPdf.Value)),
                ("ClienteSolicitante", company),
                ("Identificacao", identification),
                ("SituacaoRelatorio", situation),
                ("DataEmissao", published),
                ("DataPublicacao", published));

        Insert(
            "dbo.RelatorioEmissao",
            ("Oid", Text(oid)),
            ("Identificacao", identification),
            ("PdfAssinado", signedPdf is null ? null : Text(signedPdf.Value)),
            ("PdfLiberado", new byte[] { 0x99, 0x99 }),
            ("GCRecord", deleted),
            ("Revisao", revision),
            ("RelatorioEnsaioSubstituto", replacedBy is null ? null : Text(replacedBy.Value)),
            ("DataEmissao", published),
            ("DataPublicacao", published),
            ("Solicitacao", request is null ? null : Text(request.Value)));

        return oid;
    }

    public Guid AddReportIssueOfRequest(Guid request, string identification, int? deleted = null, Guid? signedPdf = null)
    {
        Guid oid = Guid.NewGuid();

        Insert(
            "dbo.RelatorioEmissao",
            ("Oid", Text(oid)),
            ("Identificacao", identification),
            ("PdfAssinado", signedPdf is null ? null : Text(signedPdf.Value)),
            ("GCRecord", deleted),
            ("Revisao", 0),
            ("Solicitacao", Text(request)));

        return oid;
    }

    public Guid AddFile(string? fileName, byte[]? content, int? deleted = null)
    {
        Guid oid = Guid.NewGuid();

        Insert(
            "dbo.FileData",
            ("Oid", Text(oid)),
            ("size", content?.Length),
            ("FileName", fileName),
            ("Content", content),
            ("OptimisticLockField", 0),
            ("GCRecord", deleted));

        return oid;
    }

    public void Dispose()
    {
        _disposed = true;
        _connection.Dispose();
    }

    private static object? ValueOf(JsonProperty column)
    {
        JsonElement value = column.Value;

        return value.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.GetInt64(),
            JsonValueKind.String when BinaryColumns.Contains(column.Name) => Convert.FromBase64String(value.GetString()!),
            _ => value.GetString()
        };
    }

    private void Prepare(SqliteConnection connection)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        connection.CreateCollation(
            AutoLabQueries.OrdinalCollation,
            (left, right) => string.CompareOrdinal(left, right));

        connection.CreateCollation(
            AutoLabQueries.CaseInsensitiveCollation,
            (left, right) => string.Compare(
                left.TrimEnd(' '), right.TrimEnd(' '), StringComparison.OrdinalIgnoreCase));

        using SqliteCommand attach = connection.CreateCommand();
        attach.CommandText = _attachment;
        attach.ExecuteNonQuery();
    }

    private static string Text(Guid value)
    {
        return value.ToString().ToUpperInvariant();
    }

    private void Insert(string table, params (string Column, object? Value)[] values)
    {
        using SqliteCommand command = _connection.CreateCommand();

        command.CommandText =
            $"INSERT INTO {table} ({string.Join(", ", values.Select(value => value.Column))}) "
            + $"VALUES ({string.Join(", ", values.Select((_, index) => "$p" + index))})";

        for (int index = 0; index < values.Length; index++)
            command.Parameters.AddWithValue("$p" + index, values[index].Value ?? DBNull.Value);

        command.ExecuteNonQuery();
    }

    private sealed class PreparedConnections(Action<SqliteConnection> prepare) : DbConnectionInterceptor
    {
        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            prepare((SqliteConnection)connection);
        }

        public override Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            prepare((SqliteConnection)connection);
            return Task.CompletedTask;
        }
    }

    private sealed class CommandRecorder : DbCommandInterceptor
    {
        private readonly List<string> _commands;

        public CommandRecorder(List<string> commands)
        {
            _commands = commands;
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        private void Record(DbCommand command)
        {
            lock (_commands) _commands.Add(command.CommandText);
        }
    }
}
