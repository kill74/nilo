using Nilo.Domain;

namespace Nilo.Domain.Tests;

public sealed class TaskNameTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("import-customers")]
    [InlineData("a1")]
    [InlineData("0123456789")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijkl")] // 64 chars
    public void ValidNamesAreAccepted(string name) => Assert.True(TaskName.IsValid(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-import")]
    [InlineData("Import")]
    [InlineData("import_customers")]
    [InlineData("import customers")]
    [InlineData("import.customers")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklm")] // 65 chars
    public void InvalidNamesAreRejected(string? name) => Assert.False(TaskName.IsValid(name));
}
