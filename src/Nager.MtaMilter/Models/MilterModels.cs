using System.Net;

namespace Nager.MtaMilter.Models
{
    /// <summary>
    /// Address family of the SMTP client (SMFIA_*)
    /// </summary>
    public enum MilterAddressFamily : byte
    {
        /// <summary>Unknown, no address available</summary>
        Unknown = (byte)'U',

        /// <summary>Unix domain socket</summary>
        Unix = (byte)'L',

        /// <summary>IPv4</summary>
        Inet = (byte)'4',

        /// <summary>IPv6</summary>
        Inet6 = (byte)'6',
    }

    /// <summary>
    /// Information about the SMTP client connected to the MTA (SMFIC_CONNECT)
    /// </summary>
    /// <param name="Hostname">Hostname of the SMTP client (reverse DNS or <c>[ip]</c>)</param>
    /// <param name="Family">Address family</param>
    /// <param name="Port">Remote port, 0 if unknown</param>
    /// <param name="Address">Address as sent by the MTA (IP address or unix socket path)</param>
    /// <param name="IpAddress">Parsed IP address, null for unix sockets or unknown families</param>
    public sealed record MilterConnectInfo(
        string Hostname,
        MilterAddressFamily Family,
        ushort Port,
        string? Address,
        IPAddress? IpAddress);

    /// <summary>
    /// Envelope address of MAIL FROM or RCPT TO
    /// </summary>
    /// <param name="Address">Address without angle brackets, empty for the null sender</param>
    /// <param name="Parameters">ESMTP parameters, e.g. <c>SIZE=1234</c></param>
    public sealed record MilterEnvelopeAddress(
        string Address,
        IReadOnlyList<string> Parameters);

    /// <summary>
    /// Message header
    /// </summary>
    /// <param name="Name">Header name</param>
    /// <param name="Value">Header value</param>
    public sealed record MilterHeader(
        string Name,
        string Value);
}
