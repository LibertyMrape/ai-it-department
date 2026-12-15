using System.Globalization;
using AiItDepartment.Core.Reporting;

namespace AiItDepartment.Core.Network;

/// <summary>Pure rules that turn raw measurements into a diagnosis a shop owner can act on.</summary>
public static class NetworkAnalyzer
{
    public const double HighLatencyMs = 150;
    public const double ElevatedLatencyMs = 80;
    public const double HighJitterMs = 30;
    public const double LossWarnPercent = 1;
    public const double LossCriticalPercent = 5;
    public const double SlowDnsMs = 150;
    public const double VerySlowDnsMs = 500;
    public const double GatewaySlowMs = 20;
    public const double PoorThroughputMbps = 5;

    public static IReadOnlyList<Finding> Analyze(NetworkMeasurements m, double? expectedDownMbps = null)
    {
        ArgumentNullException.ThrowIfNull(m);
        var findings = new List<Finding>();
        static string F(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);

        var primary = m.Primary;
        if (primary is null)
        {
            findings.Add(new Finding(Severity.Critical, "No active network connection",
                "No network adapter has a default gateway, so this computer is not connected to a router.",
                ["Check the network cable is clicked in, or that Wi-Fi is switched on and connected.",
                 "Restart the router (unplug for 30 seconds).",
                 "If other devices also cannot connect, call your internet provider."]));
        }

        var reachable = m.Pings.Where(p => p.Reachable).ToList();
        var wifi = primary?.IsWireless == true;
        // A finished download proves the internet works even when every ping is blocked
        // (cloud servers and many business firewalls drop ping).
        var downloadWorked = m.Throughput is { Success: true, Bytes: > 0 };

        // Gateway (LAN) health separates "your Wi-Fi/router" from "your ISP".
        var lanProblem = false;
        var lanHealthy = false;
        if (m.Gateway is { } gw)
        {
            if (!gw.Reachable && downloadWorked)
            {
                findings.Add(new Finding(Severity.Info, "Router does not answer pings",
                    $"The router at {gw.Host} ignores ping, which is common. The speed test still downloaded, so the router is passing traffic.", []));
            }
            else if (!gw.Reachable)
            {
                findings.Add(new Finding(Severity.Warning, "Router did not answer pings",
                    $"The router at {gw.Host} did not reply. Some routers block ping, so this is only a problem if browsing is also failing.",
                    ["Restart the router.", "Check the cable or Wi-Fi signal between this PC and the router."]));
            }
            else if (gw.AvgMs <= GatewaySlowMs && gw.LossPercent < LossWarnPercent)
            {
                lanHealthy = true;
                findings.Add(Finding.Ok("Link to your router is healthy",
                    $"Router {gw.Host} answers in {F(gw.AvgMs ?? 0)} ms with no loss, so {(wifi ? "Wi-Fi" : "your office network")} is not the bottleneck — any problems below are on the internet provider's side."));
            }
            else
            {
                lanProblem = true;
                findings.Add(new Finding(Severity.Warning, "Slow or unstable link to your router",
                    $"Your router ({gw.Host}) takes {F(gw.AvgMs ?? 0)} ms with {F(gw.LossPercent)}% loss — on a healthy local network this is under {GatewaySlowMs} ms with no loss. The problem is inside your office, not your internet provider.",
                    wifi
                        ? ["Move closer to the Wi-Fi router or add a mesh/access point.",
                           "Use the 5 GHz network name if available (less interference).",
                           "Plug desktops and the POS terminal in with an Ethernet cable.",
                           "Reboot the router and check for firmware updates."]
                        : ["Try a different Ethernet cable and switch port.", "Reboot the switch/router.", "Check whether someone is running a large upload/backup right now."]));
            }
        }

        if (m.Pings.Count > 0 && reachable.Count == 0 && downloadWorked)
        {
            findings.Add(new Finding(Severity.Info, "Ping is blocked on this network",
                $"None of the test hosts ({string.Join(", ", m.Pings.Select(p => p.Host))}) answered ping, but the speed test downloaded fine, so the internet is working. Latency could not be measured here.",
                ["Run the diagnosis from an office PC to measure latency and packet loss."]));
        }
        else if (m.Pings.Count > 0 && reachable.Count == 0)
        {
            findings.Add(new Finding(Severity.Critical, "Internet unreachable",
                $"None of the test hosts ({string.Join(", ", m.Pings.Select(p => p.Host))}) replied.",
                ["Check the router's internet/WAN light.", "Restart the router and modem.",
                 "If the line is still down after 5 minutes, log a fault with your internet provider and note the time."]));
        }
        else if (reachable.Count > 0)
        {
            var avg = reachable.Average(p => p.AvgMs ?? 0);
            var loss = m.Pings.Average(p => p.LossPercent);
            var jitter = reachable.Where(p => p.JitterMs.HasValue).Select(p => p.JitterMs!.Value).DefaultIfEmpty(0).Average();

            if (avg >= HighLatencyMs)
            {
                findings.Add(new Finding(Severity.Critical, "High latency",
                    $"Average round-trip time is {F(avg)} ms (good is under {ElevatedLatencyMs} ms). Video calls will lag and cloud apps will feel sluggish.",
                    LatencySteps(wifi, lanProblem)));
            }
            else if (avg >= ElevatedLatencyMs)
            {
                findings.Add(new Finding(Severity.Warning, "Elevated latency",
                    $"Average round-trip time is {F(avg)} ms. Usable, but calls may stutter at busy times.",
                    LatencySteps(wifi, lanProblem)));
            }
            else
            {
                findings.Add(Finding.Ok("Latency is healthy", $"Average round-trip time is {F(avg)} ms."));
            }

            if (loss >= LossCriticalPercent)
            {
                findings.Add(new Finding(Severity.Critical, "Packet loss",
                    $"{F(loss)}% of test packets were lost. This causes dropped calls, failed card payments and slow page loads.",
                    lanProblem
                        ? ["Fix the local Wi-Fi/cable issue first (see above).", "Re-test; if loss remains, report it to your ISP with this report attached."]
                        : lanHealthy
                            ? ["Your router link is clean, so the loss is upstream: log a fault with your internet provider and attach this report.", "Ask them to check line signal levels and congestion.", "Re-test at a quiet time (e.g. early morning) to see whether it is congestion."]
                            : ["Report the loss to your internet provider with this report attached.", wifi ? "Re-test on a cable to rule out Wi-Fi." : "Ask them to check line signal levels."]));
            }
            else if (loss >= LossWarnPercent)
            {
                findings.Add(new Finding(Severity.Warning, "Some packet loss",
                    $"{F(loss)}% packet loss detected. Occasional loss is tolerable but should be 0% on a good connection.",
                    ["Re-run the test at a different time of day.", wifi ? "Try a wired connection to rule out Wi-Fi." : "Check cables and switch ports."]));
            }

            if (jitter >= HighJitterMs)
            {
                findings.Add(new Finding(Severity.Warning, "Unstable connection (jitter)",
                    $"Latency varies by ~{F(jitter)} ms between packets, which makes voice and video choppy.",
                    ["Avoid large downloads/backups during business hours or schedule them overnight.",
                     "Enable QoS on the router to prioritise voice/video.",
                     wifi ? "Switch to a wired connection or 5 GHz Wi-Fi." : "Ask your ISP whether the line is congested."]));
            }
        }

        var dnsOk = m.Dns.Where(d => d.Success).ToList();
        if (m.Dns.Count > 0 && dnsOk.Count == 0)
        {
            findings.Add(new Finding(Severity.Critical, "DNS is not working",
                "Website names could not be translated to addresses, so browsing fails even if the line is up.",
                ["Set DNS servers on the router to 1.1.1.1 and 8.8.8.8.", "Restart the router.", "Run 'ipconfig /flushdns' on Windows PCs."]));
        }
        else if (dnsOk.Count > 0)
        {
            var dnsAvg = dnsOk.Average(d => d.ElapsedMs);
            if (dnsAvg >= SlowDnsMs)
            {
                findings.Add(new Finding(dnsAvg >= VerySlowDnsMs ? Severity.Critical : Severity.Warning, "Slow DNS lookups",
                    $"Name lookups take {F(dnsAvg)} ms on average (good is under 50 ms). Every new website or app connection waits this long before it starts.",
                    ["Change the router's DNS servers to a fast public resolver such as 1.1.1.1 (Cloudflare) or 8.8.8.8 (Google).",
                     "Restart the router so devices pick up the new DNS.",
                     "Re-run this diagnosis to confirm the improvement."]));
            }
            else
            {
                findings.Add(Finding.Ok("DNS is fast", $"Name lookups average {F(dnsAvg)} ms."));
            }
        }

        if (m.Throughput is { } t)
        {
            if (!t.Success)
            {
                findings.Add(new Finding(Severity.Warning, "Speed test failed",
                    $"Could not download the test file: {t.Error}.", ["Check that the test URL is reachable from your network.", "Try again in a few minutes."]));
            }
            else if (expectedDownMbps is { } expected && expected > 0 && t.Mbps < expected * 0.5)
            {
                findings.Add(new Finding(Severity.Warning, "Slower than the plan you pay for",
                    $"Measured {F(t.Mbps)} Mbps against an expected {F(expected)} Mbps.",
                    ["Test from a wired PC with nothing else running.",
                     "If wired is also slow, log a fault with your ISP and attach this report.",
                     "If only Wi-Fi is slow, upgrade the router or add an access point."]));
            }
            else if (t.Mbps < PoorThroughputMbps)
            {
                findings.Add(new Finding(Severity.Warning, "Low download speed",
                    $"Measured {F(t.Mbps)} Mbps, which is tight for more than one or two people.",
                    ["Run the sizing tool to see what speed your business needs.", "Check whether a device is hogging bandwidth (updates, backups, streaming)."]));
            }
            else
            {
                findings.Add(Finding.Ok("Download speed OK", $"Measured {F(t.Mbps)} Mbps."));
            }
        }

        if (wifi && findings.Any(f => f.Severity >= Severity.Warning) && !lanProblem && !lanHealthy)
        {
            findings.Add(new Finding(Severity.Info, "You are on Wi-Fi",
                $"This PC is connected over Wi-Fi ({primary!.Name}). Wi-Fi adds latency and is affected by walls and neighbours' networks.",
                ["Repeat the test on a cable to see whether Wi-Fi is the bottleneck."]));
        }

        return findings;
    }

    public static string Verdict(IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var worst = findings.Select(f => f.Severity).DefaultIfEmpty(Severity.Good).Max();
        return worst switch
        {
            Severity.Critical => "Poor",
            Severity.Warning => "Degraded",
            _ => "Healthy",
        };
    }

    private static string[] LatencySteps(bool wifi, bool lanProblem) => lanProblem
        ? ["Fix the local network first — the delay starts between this PC and your router."]
        : wifi
            ? ["Compare with a wired connection to rule out Wi-Fi.", "Pause cloud backups/updates during the day.", "If wired is also slow, ask your ISP about congestion or consider fibre."]
            : ["Pause large uploads/backups during working hours.", "Ask your ISP about congestion on your line.", "Satellite/LTE links have higher latency by nature; fibre is usually under 20 ms."];
}
