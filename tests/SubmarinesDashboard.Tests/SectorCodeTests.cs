using Xunit;

namespace SubmarinesDashboard.Tests;

public class SectorCodeTests
{
    [Theory]
    [InlineData("Unidentified Derelict (J)", "J")]
    [InlineData("the Wreckage of Discovery I (O)", "O")]
    [InlineData("concealed bay (R)", "R")]
    [InlineData("the Wreckage of the Headway (Z)", "Z")]
    [InlineData("  Ocean (A-1)  ", "A-1")]
    public void Extracts_the_parenthesised_suffix(string destination, string expected)
    {
        Assert.Equal(expected, SectorCode.FromDestination(destination, 42));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("No suffix here")]
    [InlineData("Broken (")]
    [InlineData("Empty ()")]
    [InlineData("Too long (ABCDEFGHIJKLMNOPQ)")]
    [InlineData("Bad chars (J K)")]
    public void Falls_back_to_the_row_id_when_no_valid_suffix_exists(string? destination)
    {
        Assert.Equal("42", SectorCode.FromDestination(destination, 42));
    }

    [Theory]
    [InlineData("J", true)]
    [InlineData("A-1", true)]
    [InlineData("a1", true)]
    [InlineData("J K", false)]
    [InlineData("(J)", false)]
    [InlineData("", false)]
    [InlineData("ABCDEFGHIJKLMNOPQ", false)]
    public void Validates_codes(string candidate, bool expected)
    {
        Assert.Equal(expected, SectorCode.IsValid(candidate));
    }
}
