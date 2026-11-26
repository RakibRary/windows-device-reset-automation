using System.Windows.Media;

namespace BreakFix.Ui;

/// <summary>
/// A small set of chunky, retro pixel-tech icons drawn as vector geometry on a 16x16 grid.
/// Rendered with aliased edges (see the XAML) for a crisp, old-school look. Kept monochrome
/// so callers can tint them (module icons follow the check status; tile icons use the accent).
/// </summary>
public static class RetroIcons
{
    // Person / account
    public static Geometry Person { get; } = Frozen("M6,2 H10 V6 H6 Z M4,15 V11 H6 V10 H10 V11 H12 V15 Z");

    // Padlock (with keyhole)
    public static Geometry Lock { get; } = Frozen(
        "F0 M3,7 H13 V15 H3 Z M5,7 V4 H11 V7 H9 V5 H7 V7 Z M7,10 H9 V13 H7 Z");

    // Cloud
    public static Geometry Cloud { get; } = Frozen(
        "M2,14 H14 V15 H2 Z M3,11 H13 V14 H3 Z M5,9 H9 V11 H5 Z M8,8 H12 V11 H8 Z");

    // Globe (web / browsers)
    public static Geometry Globe { get; } = Frozen(
        "F0 M6,2 H10 L14,6 V10 L10,14 H6 L2,10 V6 Z M2,8 H14 V9 H2 Z M7,2 H8 V14 H7 Z");

    // Envelope (mail / Outlook)
    public static Geometry Envelope { get; } = Frozen("F0 M2,4 H14 V12 H2 Z M2,4 L8,9 L14,4 Z");

    // Rack server (network drives)
    public static Geometry Server { get; } = Frozen(
        "F0 M2,3 H14 V7 H2 Z M2,9 H14 V13 H2 Z M11,4 H12 V6 H11 Z M11,10 H12 V12 H11 Z");

    // Printer
    public static Geometry Printer { get; } = Frozen(
        "F0 M4,2 H12 V6 H4 Z M2,6 H14 V11 H2 Z M5,11 H11 V14 H5 Z M11,7 H12 V8 H11 Z");

    // Floppy disk (disk / save)
    public static Geometry Floppy { get; } = Frozen(
        "F0 M2,2 H11 L14,5 V14 H2 Z M4,9 H12 V13 H4 Z M9,3 H11 V6 H9 Z");

    // Folder
    public static Geometry Folder { get; } = Frozen("M2,4 H6 L8,6 H14 V13 H2 Z");

    // Document / file
    public static Geometry File { get; } = Frozen(
        "F0 M4,2 H10 L13,5 V15 H4 Z M10,2 L10,5 H13 Z M6,8 H11 V9 H6 Z M6,11 H11 V12 H6 Z");

    // Sticky note (folded corner)
    public static Geometry Note { get; } = Frozen(
        "F0 M3,3 H13 V11 L11,13 H3 Z M11,11 H13 L11,13 Z M5,6 H11 V7 H5 Z M5,9 H8 V10 H5 Z");

    // Signal bars (Wi-Fi)
    public static Geometry Wifi { get; } = Frozen(
        "M3,10 H5 V14 H3 Z M6,8 H8 V14 H6 Z M9,5 H11 V14 H9 Z M12,2 H14 V14 H12 Z");

    // Package / archive (zip)
    public static Geometry Box { get; } = Frozen(
        "F0 M2,5 H14 V7 H2 Z M3,7 H13 V14 H3 Z M7,7 H9 V14 H7 Z");

    // Star / bookmark
    public static Geometry Star { get; } = Frozen(
        "M8,2 L10,6 L14,6 L11,9 L12,14 L8,11 L4,14 L5,9 L2,6 L6,6 Z");

    // CRT monitor (header)
    public static Geometry Monitor { get; } = Frozen(
        "F0 M2,3 H14 V11 H2 Z M3,4 H13 V10 H3 Z M6,11 H10 V13 H6 Z M4,13 H12 V14 H4 Z");

    // Hazard / warning triangle with an exclamation (background shows through the cut-outs)
    public static Geometry Hazard { get; } = Frozen(
        "F0 M8,1 L15,14 H1 Z M7.2,5 H8.8 V9.4 H7.2 Z M7.2,10.6 H8.8 V12.2 H7.2 Z");

    // Shield with a check-mark cut out (READY TO WIPE banner)
    public static Geometry Shield { get; } = Frozen(
        "F0 M8,1 L14,3 V8 L8,15 L2,8 V3 Z M6,8 L7.4,10.2 L11,5.4 L10,4.6 L7.3,8.1 L6.8,7.2 Z");

    // Battery with two charge bars (Battery / Power module)
    public static Geometry Battery { get; } = Frozen(
        "F0 M2,5 H13 V11 H2 Z M3.3,6.3 H11.7 V9.7 H3.3 Z M13,7 H14.3 V9 H13 Z " +
        "M4,6.9 H6 V9.1 H4 Z M6.6,6.9 H8.6 V9.1 H6.6 Z");

    // Hourglass (Pending Reboot module)
    public static Geometry Hourglass { get; } = Frozen(
        "M4,2 H12 V4 L8,8 L12,12 V14 H4 V12 L8,8 L4,4 Z");

    // Play triangle (Auto Run)
    public static Geometry Play { get; } = Frozen("M4,3 L13,8 L4,13 Z");

    // Sync — two arrows forming a circle (24-unit space)
    public static Geometry UpdateSync { get; } = Frozen(
        "M12 4V1L8 5l4 4V6c3.31 0 6 2.69 6 6 0 1.01-.25 1.97-.7 2.8l1.46 1.46" +
        "C19.54 15.03 20 13.57 20 12c0-4.42-3.58-8-8-8z" +
        "m0 14c-3.31 0-6-2.69-6-6 0-1.01.25-1.97.7-2.8L5.24 7.74" +
        "C4.46 8.97 4 10.43 4 12c0 4.42 3.58 8 8 8v3l4-4-4-4v3z");

    // Check mark (badge: no pending updates)
    public static Geometry Check { get; } = Frozen("M6,12 L2,8 L3.5,6.5 L6,9 L12.5,2.5 L14,4 Z");

    // Exclamation (badge: update pending)
    public static Geometry Exclaim { get; } = Frozen("M6.6,2 H9.4 V9.5 H6.6 Z M6.6,11 H9.4 V13.8 H6.6 Z");

    // Microchip (fallback)
    public static Geometry Chip { get; } = Frozen(
        "F0 M5,4 H11 V12 H5 Z M7,6 H9 V10 H7 Z M3,6 H5 V7 H3 Z M3,9 H5 V10 H3 Z " +
        "M11,6 H13 V7 H11 Z M11,9 H13 V10 H11 Z");

    /// <summary>Maps a module/check id to its icon.</summary>
    public static Geometry ForModule(string id) => id switch
    {
        "disk-health" => Chip,
        "battery" => Battery,
        "pending-reboot" => Hourglass,
        "disk-space" => Floppy,
        "account-type" => Person,
        "bitlocker" => Lock,
        "onedrive" => Cloud,
        "google-chrome" or "microsoft-edge" or "firefox" => Globe,
        "outlook-pst" => Envelope,
        "network-drives" => Server,
        "printers" => Printer,
        "installed-apps" => Box,
        _ => Chip
    };

    // App logo: retro alien head (13x13 grid; the eyes are holes)
    public static Geometry Alien { get; } = Frozen("M4,0 H9 V1 H4 Z M2,1 H11 V2 H2 Z M1,2 H12 V3 H1 Z M0,3 H13 V4 H0 Z M0,4 H13 V5 H0 Z M0,5 H1 V6 H0 Z M3,5 H10 V6 H3 Z M12,5 H13 V6 H12 Z M0,6 H1 V7 H0 Z M4,6 H9 V7 H4 Z M12,6 H13 V7 H12 Z M0,7 H2 V8 H0 Z M5,7 H8 V8 H5 Z M11,7 H13 V8 H11 Z M1,8 H3 V9 H1 Z M5,8 H8 V9 H5 Z M10,8 H12 V9 H10 Z M2,9 H11 V10 H2 Z M3,10 H10 V11 H3 Z M4,11 H9 V12 H4 Z M5,12 H8 V13 H5 Z");

    private static Geometry Frozen(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
