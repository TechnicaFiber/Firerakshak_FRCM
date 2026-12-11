using FluentAssertions;
using FRCM.Services;
using Xunit;

namespace FRCM.Tests;

public class NetworkValidationTests
{
    [Theory]
    [InlineData("255.255.255.0", true)]
    [InlineData("255.255.255.128", true)]
    [InlineData("255.255.255.192", true)]
    [InlineData("255.255.255.252", true)]
    [InlineData("255.255.255.254", true)]
    [InlineData("255.255.255.255", true)]
    [InlineData("255.255.0.0", true)]
    [InlineData("255.0.0.0", true)]
    [InlineData(" 255.255.255.0 ", true)]
    [InlineData("255.255. 255.0", false)]
    [InlineData("255.255.255.111", false)]
    [InlineData("255.255.0.255", false)]
    [InlineData("255.255.255.256", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255", false)]
    [InlineData("255.255.255.0.0", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsValidSubnetMask_ValidatesContiguousBinaryMaskWithoutHardcoding(string? subnetMask, bool expected)
    {
        NetworkValidationHelper.IsValidSubnetMask(subnetMask).Should().Be(expected);
    }

    [Theory]
    [InlineData("192.168.1.50", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData(" 192.168.24.11 ", true)]
    [InlineData("192.168. 1.50", false)]
    [InlineData("192.168.1. 50", false)]
    [InlineData("255.255.255.256", false)]
    [InlineData("300.1.1.1", false)]
    [InlineData("192.168.1", false)]
    [InlineData("192.168.1.1.1", false)]
    [InlineData("192.168..1", false)]
    [InlineData("-1.0.0.1", false)]
    [InlineData("+192.168.1.1", false)]
    [InlineData("192.168.a.1", false)]
    [InlineData("127.1", false)]
    [InlineData("0x7f.0.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsValidIPv4_EnforcesStrictFourOctetsAndNoInternalWhitespace(string? ipAddress, bool expected)
    {
        NetworkValidationHelper.IsValidIPv4(ipAddress).Should().Be(expected);
    }

    [Theory]
    [InlineData("192.168.1.50", "255.255.255.0", true)]
    [InlineData("192.168.1.0", "255.255.255.0", false)]
    [InlineData("192.168.1.255", "255.255.255.0", false)]
    [InlineData("192.168.1.0", "255.255.0.0", true)]
    [InlineData("192.168.1.255", "255.255.0.0", true)]
    [InlineData("192.168.0.0", "255.255.0.0", false)]
    [InlineData("192.168.255.255", "255.255.0.0", false)]
    [InlineData("192.168.1.127", "255.255.255.128", false)]
    [InlineData("192.168.1.128", "255.255.255.128", false)]
    [InlineData("192.168.1.129", "255.255.255.128", true)]
    [InlineData("10.0.0.63", "255.255.255.192", false)]
    [InlineData("10.0.0.64", "255.255.255.192", false)]
    [InlineData("10.0.0.65", "255.255.255.192", true)]
    [InlineData("192.168.1.4", "255.255.255.252", false)]
    [InlineData("192.168.1.5", "255.255.255.252", true)]
    [InlineData("192.168.1.6", "255.255.255.252", true)]
    [InlineData("192.168.1.7", "255.255.255.252", false)]
    [InlineData("192.168.1.0", "255.255.255.254", true)]
    [InlineData("192.168.1.1", "255.255.255.254", true)]
    [InlineData("192.168.1.50", "255.255.255.255", true)]
    [InlineData("10.20.30.0", "255.255.255.255", true)]
    [InlineData("192.168.1.50", "255.255.255.111", false)]
    [InlineData("192.168.1.50", "0.0.0.0", false)]
    [InlineData("0.0.0.0", "255.255.255.0", false)]
    [InlineData("0.10.20.30", "255.255.255.0", false)]
    [InlineData("255.255.255.255", "255.255.255.255", false)]
    [InlineData("127.0.0.1", "255.0.0.0", false)]
    [InlineData("127.0.0.2", "255.255.255.0", false)]
    [InlineData("224.0.0.1", "255.255.255.0", false)]
    [InlineData("240.0.0.1", "255.255.255.0", false)]
    public void IsValidLanHostAddress_RejectsSpecialAddressesNetworkBroadcastAndInvalidSubnets(
        string ipAddress,
        string subnetMask,
        bool expected)
    {
        NetworkValidationHelper.IsValidLanHostAddress(ipAddress, subnetMask).Should().Be(expected);
    }

    [Theory]
    [InlineData("", "192.168.1.50", "255.255.255.0", true, true)]
    [InlineData("   ", "192.168.1.50", "255.255.255.0", true, true)]
    [InlineData("", "192.168.1.50", "255.255.255.0", false, false)]
    [InlineData("192.168.1.1", "192.168.1.50", "255.255.255.0", true, true)]
    [InlineData("192.168.1.129", "192.168.1.200", "255.255.255.128", true, true)]
    [InlineData("192.168.2.1", "192.168.1.50", "255.255.255.0", true, false)]
    [InlineData("192.168.1.1", "192.168.1.200", "255.255.255.128", true, false)]
    [InlineData("192.168.1.50", "192.168.1.50", "255.255.255.0", true, false)]
    [InlineData("192.168.1.0", "192.168.1.50", "255.255.255.0", true, false)]
    [InlineData("192.168.1.255", "192.168.1.50", "255.255.255.0", true, false)]
    [InlineData("192.168.1.1", "192.168.1.50", "255.255.255.111", true, false)]
    public void IsValidGateway_ValidatesOptionalEmptySubnetCompatibilityAndDistinctness(
        string gateway,
        string hostIp,
        string subnetMask,
        bool allowEmpty,
        bool expected)
    {
        NetworkValidationHelper.IsValidGateway(gateway, hostIp, subnetMask, allowEmpty).Should().Be(expected);
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST", true)]
    [InlineData(" localhost ", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData(" 127.0.0.1 ", true)]
    [InlineData("192.168.1.100", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("127.0.0.2", false)]
    [InlineData("127.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("0.1.2.3", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("192.168. 1.1", false)]
    [InlineData("192.168.1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidLocalDevEndpoint_AllowsLocalhostAndExact127001OnlyForLoopback(
        string? endpoint,
        bool expected)
    {
        NetworkValidationHelper.IsValidLocalDevEndpoint(endpoint).Should().Be(expected);
    }

    [Theory]
    [InlineData("192.168.24.11", true)]
    [InlineData("10.10.10.10", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("192.168. 24.11", false)]
    [InlineData("192.168.24", false)]
    public void IsValidLanIpWithoutSubnet_RejectsSpecialAndMalformedAddresses(
        string ipAddress,
        bool expected)
    {
        NetworkValidationHelper.IsValidLanIpWithoutSubnet(ipAddress, out _).Should().Be(expected);
    }
}
