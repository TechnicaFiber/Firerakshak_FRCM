using System;
using System.Globalization;
using System.Linq;

namespace FRCM.Services
{
    /// <summary>
    /// Shared validation helpers for IPv4 addresses, contiguous subnet masks,
    /// LAN host addresses, optional gateways, and local development endpoints.
    /// </summary>
    public static class NetworkValidationHelper
    {
        private const uint ClassAMask = 0xFF000000u;
        private const uint LoopbackNet = 0x7F000000u;
        private const uint LoopbackHost = 0x7F000001u;
        private const uint MulticastStart = 0xE0000000u;
        private const uint BroadcastAllOnes = 0xFFFFFFFFu;

        /// <summary>
        /// Parses a strict dotted-quad IPv4 address (four decimal octets 0-255).
        /// Leading/trailing whitespace is trimmed; internal whitespace, signs,
        /// shorthand notations, and extra/missing octets are rejected.
        /// </summary>
        public static bool TryParseIPv4(string? value, out uint address)
        {
            address = 0;

            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();
            if (trimmed.Any(char.IsWhiteSpace))
                return false;

            string[] octets = trimmed.Split('.');
            if (octets.Length != 4)
                return false;

            uint parsed = 0;
            foreach (string octet in octets)
            {
                if (!byte.TryParse(octet, NumberStyles.None, CultureInfo.InvariantCulture, out byte octetValue))
                    return false;

                parsed = (parsed << 8) | octetValue;
            }

            address = parsed;
            return true;
        }

        /// <summary>
        /// Validates that a string is a strict dotted-quad IPv4 address (four 0-255 octets).
        /// </summary>
        public static bool IsValidIPv4(string? value)
        {
            return TryParseIPv4(value, out _);
        }

        /// <summary>
        /// Parses a dotted-quad subnet mask and verifies that it contains contiguous binary 1s
        /// followed by contiguous binary 0s (rejects 0.0.0.0).
        /// </summary>
        public static bool TryParseSubnetMask(string? subnetMask, out uint mask)
        {
            if (!TryParseIPv4(subnetMask, out mask))
                return false;

            uint invertedMask = ~mask;
            return mask != 0 && (invertedMask & (invertedMask + 1)) == 0;
        }

        /// <summary>
        /// Validates that a subnet mask is a valid dotted-quad IPv4 mask containing
        /// consecutive binary 1s followed by consecutive binary 0s (rejects 0.0.0.0).
        /// </summary>
        public static bool IsValidSubnetMask(string? subnetMask)
        {
            return TryParseSubnetMask(subnetMask, out _);
        }

        /// <summary>
        /// Validates a LAN host IPv4 address without requiring a subnet mask input
        /// (rejects 0.0.0.0/8, 127.0.0.0/8, multicast, reserved 240.0.0.0+, and 255.255.255.255).
        /// </summary>
        public static bool IsValidLanIpWithoutSubnet(string? ipAddress, out string error)
        {
            error = string.Empty;

            if (!TryParseIPv4(ipAddress, out uint addr))
            {
                error = "Invalid IPv4 address format.";
                return false;
            }

            return IsValidUnicastHostBase(addr, out error);
        }

        /// <summary>
        /// Validates a LAN host IPv4 address against a valid subnet mask.
        /// Fails if the subnet mask is invalid. Rejects 0.0.0.0/8, 127.0.0.0/8,
        /// multicast/reserved/255.255.255.255, and for prefixes shorter than /31 rejects
        /// network and broadcast addresses. Allows /31 and /32 point-to-point/host masks.
        /// </summary>
        public static bool IsValidLanHostAddress(string? ipAddress, string? subnetMask, out string error)
        {
            error = string.Empty;

            if (!TryParseIPv4(ipAddress, out uint addr))
            {
                error = "Invalid IPv4 address format.";
                return false;
            }

            if (!TryParseSubnetMask(subnetMask, out uint mask))
            {
                error = "Invalid subnet mask.";
                return false;
            }

            if (!IsValidUnicastHostBase(addr, out error))
                return false;

            uint hostMask = ~mask;
            if (hostMask > 1)
            {
                uint hostPart = addr & hostMask;
                if (hostPart == 0)
                {
                    error = "Network address cannot be assigned to a host.";
                    return false;
                }

                if (hostPart == hostMask)
                {
                    error = "Subnet broadcast address cannot be assigned to a host.";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Overload returning only a boolean result for LAN host address validation.
        /// </summary>
        public static bool IsValidLanHostAddress(string? ipAddress, string? subnetMask)
        {
            return IsValidLanHostAddress(ipAddress, subnetMask, out _);
        }

        /// <summary>
        /// Validates an optional or required gateway IPv4 address for the configured IP and subnet.
        /// When non-empty, checks IPv4 syntax, valid LAN host eligibility, subnet membership,
        /// and ensures gateway != device IP.
        /// </summary>
        public static bool IsValidGateway(string? gateway, string? ipAddress, string? subnetMask, bool allowEmpty, out string error)
        {
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(gateway))
            {
                if (allowEmpty)
                    return true;

                error = "Gateway IP address is required.";
                return false;
            }

            if (!TryParseIPv4(gateway, out uint gwAddr))
            {
                error = "Invalid Gateway IPv4 address format.";
                return false;
            }

            if (!TryParseSubnetMask(subnetMask, out uint mask))
            {
                error = "Invalid subnet mask.";
                return false;
            }

            if (!TryParseIPv4(ipAddress, out uint hostAddr))
            {
                error = "Invalid device IPv4 address.";
                return false;
            }

            if (!IsValidLanHostAddress(gateway, subnetMask, out string hostError))
            {
                error = $"Invalid Gateway: {hostError}";
                return false;
            }

            if ((gwAddr & mask) != (hostAddr & mask))
            {
                error = "Gateway must belong to the same subnet as the IP address.";
                return false;
            }

            if (gwAddr == hostAddr)
            {
                error = "Gateway cannot be the same as the IP address.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Overload returning only a boolean result for gateway validation.
        /// </summary>
        public static bool IsValidGateway(string? gateway, string? ipAddress, string? subnetMask, bool allowEmpty = true)
        {
            return IsValidGateway(gateway, ipAddress, subnetMask, allowEmpty, out _);
        }

        /// <summary>
        /// Validates a server connection endpoint used by startup/reconnection popups.
        /// Allows 'localhost' (case-insensitive), exact '127.0.0.1', or any valid unicast host IPv4.
        /// Rejects other 127.x.x.x loopback addresses, 0.0.0.0/8, multicast, 255.255.255.255, and malformed IPs.
        /// </summary>
        public static bool IsValidLocalDevEndpoint(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string trimmed = value.Trim();
            if (trimmed.Any(char.IsWhiteSpace))
                return false;

            if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            if (!TryParseIPv4(trimmed, out uint addr))
                return false;

            if (addr == LoopbackHost)
                return true;

            return IsValidUnicastHostBase(addr, out _);
        }

        private static bool IsValidUnicastHostBase(uint addr, out string error)
        {
            error = string.Empty;

            if ((addr & ClassAMask) == 0u)
            {
                error = "Addresses in 0.0.0.0/8 cannot be assigned as a host IP.";
                return false;
            }

            if ((addr & ClassAMask) == LoopbackNet)
            {
                error = "Loopback addresses (127.0.0.0/8) cannot be assigned as a device LAN IP.";
                return false;
            }

            if (addr == BroadcastAllOnes)
            {
                error = "Broadcast address 255.255.255.255 cannot be assigned as a host IP.";
                return false;
            }

            if (addr >= MulticastStart)
            {
                error = "Multicast and reserved addresses (224.0.0.0 - 255.255.255.255) cannot be assigned as a host IP.";
                return false;
            }

            return true;
        }
    }
}
