namespace ApiSqlDatabaseResilience.Tests.Helpers;

public static class LocalDbTestHarness
{
    private static string ConnectionString => @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;MultipleActiveResultSets=true;Trusted_Connection=True;";

    public static string GetDb(string name) => $"{ConnectionString}Database={name};";
}