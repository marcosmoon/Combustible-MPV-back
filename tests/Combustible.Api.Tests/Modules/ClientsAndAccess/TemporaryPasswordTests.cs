using Combustible.Api.Modules.ClientsAndAccess.CompanyUsers;

namespace Combustible.Api.Tests.Modules.ClientsAndAccess;

public class TemporaryPasswordTests
{
    [Fact]
    public void Generate_MixesUpperLowerDigitsAndSymbols()
    {
        for (var i = 0; i < 200; i++)
        {
            var password = TemporaryPassword.Generate();

            Assert.Equal(TemporaryPassword.Length, password.Length);
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
            Assert.Contains(password, char.IsDigit);
            Assert.Contains(password, c => !char.IsLetterOrDigit(c));
            Assert.DoesNotContain(password, c => "0O1lI".Contains(c));
        }
    }

    [Fact]
    public void Generate_ReturnsADifferentPasswordEachTime()
    {
        var passwords = Enumerable.Range(0, 100).Select(_ => TemporaryPassword.Generate()).ToHashSet();

        Assert.Equal(100, passwords.Count);
    }
}