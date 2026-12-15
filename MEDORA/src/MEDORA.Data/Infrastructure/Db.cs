using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace MEDORA.Data.Infrastructure;

/// <summary>Parametreli ADO.NET + Dapper erişimi. Tüm sorgular parametre kullanır; SQL birleştirme yalnız sabit parçalarla yapılır.</summary>
public sealed class Db
{
    public MedoraConfig Config { get; }
    private readonly string _cs;

    public Db(MedoraConfig config)
    {
        Config = config;
        _cs = config.ConnectionString();
    }

    static Db()
    {
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
    }

    public SqlConnection Open()
    {
        var c = new SqlConnection(_cs);
        c.Open();
        return c;
    }

    public async Task<SqlConnection> OpenAsync(CancellationToken ct = default)
    {
        var c = new SqlConnection(_cs);
        await c.OpenAsync(ct);
        return c;
    }

    public IEnumerable<T> Query<T>(string sql, object args = null) { using var c = Open(); return c.Query<T>(sql, args).ToList(); }
    public T One<T>(string sql, object args = null) { using var c = Open(); return c.QueryFirstOrDefault<T>(sql, args); }
    public T Scalar<T>(string sql, object args = null) { using var c = Open(); return c.ExecuteScalar<T>(sql, args); }
    public int Exec(string sql, object args = null) { using var c = Open(); return c.Execute(sql, args); }

    public DataTable Table(string sql, object args = null)
    {
        using var c = Open();
        using var r = c.ExecuteReader(sql, args);
        var t = new DataTable();
        for (int i = 0; i < r.FieldCount; i++)
        {
            var name = r.GetName(i);
            if (string.IsNullOrEmpty(name)) name = "Column" + (i + 1);
            var unique = name; int suffix = 1;
            while (t.Columns.Contains(unique)) unique = name + "_" + suffix++;
            t.Columns.Add(unique, r.GetFieldType(i));
        }
        t.BeginLoadData();
        while (r.Read())
        {
            var values = new object[r.FieldCount];
            r.GetValues(values);
            t.Rows.Add(values);
        }
        t.EndLoadData(); t.AcceptChanges();
        return t;
    }

    /// <summary>
    /// İşlemi tek transaction'da çalıştırır; hata olursa geri alır. Kilitlenme (1205) durumunda 3 kez yeniden dener.
    /// </summary>
    public T Tx<T>(Func<SqlConnection, SqlTransaction, T> work, IsolationLevel iso = IsolationLevel.ReadCommitted)
    {
        for (int attempt = 1; ; attempt++)
        {
            using var c = Open();
            using var tx = c.BeginTransaction(iso);
            try
            {
                var result = work(c, tx);
                tx.Commit();
                return result;
            }
            catch (SqlException ex) when (ex.Number == 1205 && attempt < 3)
            {
                try { tx.Rollback(); } catch { }
                Thread.Sleep(50 * attempt);
            }
            catch
            {
                try { tx.Rollback(); } catch { }
                throw;
            }
        }
    }

    public void Tx(Action<SqlConnection, SqlTransaction> work, IsolationLevel iso = IsolationLevel.ReadCommitted) => Tx<int>((c, t) => { work(c, t); return 0; }, iso);

    public static bool IsUniqueViolation(SqlException ex) => ex.Number is 2601 or 2627;
    public static bool IsCheckViolation(SqlException ex) => ex.Number == 547;

    private sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override DateOnly Parse(object value) => DateOnly.FromDateTime((DateTime)value);
        public override void SetValue(IDbDataParameter parameter, DateOnly value) { parameter.DbType = DbType.Date; parameter.Value = value.ToDateTime(TimeOnly.MinValue); }
    }
}
