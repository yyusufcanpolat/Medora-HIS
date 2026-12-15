using System.Data;
using MEDORA.Data.Infrastructure;
using Xunit;

namespace MEDORA.Tests;

public sealed class ListPagingPolicyTests
{
    [Theory]
    [InlineData(25, 25)]
    [InlineData(50, 50)]
    [InlineData(0, 25)]
    [InlineData(-1, 25)]
    [InlineData(1000, 25)]
    public void Page_size_is_restricted_to_supported_values(int requested, int expected)
        => Assert.Equal(expected, ListPaging.Size(requested));

    [Theory]
    [InlineData(0, 25, 1)]
    [InlineData(25, 25, 1)]
    [InlineData(26, 25, 2)]
    [InlineData(1200, 50, 24)]
    [InlineData(1201, 50, 25)]
    public void Page_count_includes_partial_final_page(int total, int size, int expected)
        => Assert.Equal(expected, ListPaging.LastPage(total, size));

    [Fact]
    public void Page_metadata_distinguishes_server_pages_from_snapshots()
    {
        var table = new DataTable();
        Assert.Null(ListPaging.Info(table));
        var info = new ListPageInfo { Total = 1200, Filtered = 100, Page = 2 };
        table.ExtendedProperties[ListPaging.Metadata] = info;
        Assert.Same(info, ListPaging.Info(table));
    }
}
