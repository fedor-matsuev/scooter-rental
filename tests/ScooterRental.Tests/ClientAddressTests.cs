using System.Net;
using ScooterRental.Application.Security;
using Xunit;

namespace ScooterRental.Tests;

public class ClientAddressTests
{
    [Fact]
    public void Ipv4_Key_Is_Full_Address_And_Masked_Form_Hides_Last_Octet()
    {
        var a = ClientAddress.Parse("203.0.113.57");
        Assert.Equal("203.0.113.57", a.Key);
        Assert.Equal("203.0.113.0/24", a.Masked);
        Assert.DoesNotContain("57", a.Masked);
    }

    [Fact]
    public void Ipv4_Mapped_Into_Ipv6_Is_The_Same_Client()
        => Assert.Equal(ClientAddress.Parse("203.0.113.57"), ClientAddress.Parse("::ffff:203.0.113.57"));

    [Fact]
    public void Ipv6_Addresses_From_One_Subnet_Share_A_Key()
    {
        var a = ClientAddress.Parse("2001:db8:aaaa:bbbb::1");
        var b = ClientAddress.Parse("2001:db8:aaaa:bbbb:ffff:ffff:ffff:ffff");   // тот же /64: лимит нельзя обойти сменой адреса
        var other = ClientAddress.Parse("2001:db8:aaaa:cccc::1");

        Assert.Equal(a.Key, b.Key);
        Assert.NotEqual(a.Key, other.Key);
    }

    [Fact]
    public void Ipv6_Masked_Form_Keeps_Only_48_Bits()
    {
        var a = ClientAddress.Parse("2001:db8:aaaa:bbbb::1");
        Assert.Equal("2001:db8:aaaa::/48", a.Masked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-ip")]
    [InlineData("999.1.1.1")]
    public void Garbage_Becomes_Unknown(string? text)
        => Assert.Same(ClientAddress.Unknown, ClientAddress.Parse(text));

    [Fact]
    public void Null_Address_Becomes_Unknown()
        => Assert.Same(ClientAddress.Unknown, ClientAddress.From(null));

    [Fact]
    public void Value_Semantics_Different_Addresses_Are_Not_Equal()
    {
        Assert.Equal(ClientAddress.Parse("10.0.0.1"), ClientAddress.From(IPAddress.Parse("10.0.0.1")));
        Assert.NotEqual(ClientAddress.Parse("10.0.0.1"), ClientAddress.Parse("10.0.0.2"));
    }
}
