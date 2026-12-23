// Das Plugin läuft nur unter Windows (Zwischenablage bzw. DPAPI); die Tests ebenso.
// Ohne diese Angabe meldet der Build-Check CA1416 bei jedem Aufruf in die Plugin-Klassen.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]
