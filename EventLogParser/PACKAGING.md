# Packaging EventLogParser

The project and package target .NET Framework 4.8 and include `EventLogFilter` and `EventLogXPathBuilder`. They require Windows and `wevtutil.exe` on the system PATH. Version 2.0.0 no longer supports .NET Framework 4.5.2 through 4.7.2; assess modern .NET compatibility separately.

From the repository root in Developer PowerShell for Visual Studio:

```powershell
msbuild .\EventLogParser\EventLogParser.csproj /t:Rebuild /p:Configuration=Release
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
New-Item -ItemType Directory -Force .\artifacts
nuget pack .\EventLogParser.nuspec -BasePath . -OutputDirectory .\artifacts
if ($LASTEXITCODE -ne 0) { throw 'Package creation failed.' }
```

Alternatively, .NET SDK 11 can pack the manifest after the build:

```powershell
dotnet pack .\EventLogParser.nuspec --output .\artifacts
```

Install the resulting package from the local artifacts folder into a compatible Windows .NET Framework application, then publish to an approved JFrog NuGet repository after verification. Change the package ID, author, and version to match your organization's conventions before release.

## Usage

```csharp
var filter = new EventLogParser.EventLogFilter();
filter.AddEventId(1000);
string xpath = EventLogParser.EventLogXPathBuilder.BuildXPath(filter);
var parser = new EventLogParser.EventLogParser();
var events = await parser.ReadEventsAsync(@"C:\Logs\Application.evtx", xpath, maxEvents: 1000);
```

The filter is passed to Windows Event Log as an XPath query. An empty filter produces `*`. `ReadEventsAsync` reads matching events in reverse log order, up to `maxEvents`, and sorts the selected events by timestamp descending before returning them. A limit of zero returns an empty list, and a negative limit throws `ArgumentOutOfRangeException`.

The existing `ReadEventsAsync` method still reads the selected XML into memory. Its standard error and exit status are not currently surfaced, and its cancellation token does not interrupt the output read. Provider names containing quotes are not currently escaped by the XPath builder.

## Reading pages

```csharp
var parser = new EventLogParser.EventLogParser();
EventLogParser.Models.EventContinuation next = null;
do
{
    var page = await parser.ReadPageAsync(@"C:\Logs\Application.evtx", xpath, 5000, next, cancellationToken);
    foreach (var item in page.Events)
        Console.WriteLine($"{item.TimeCreated}: {item.EventId}");
    next = page.Continuation;
} while (next != null);
```

`ReadPageAsync` returns events in reverse log order, not globally sorted by timestamp. A null continuation means no more matches. Tokens are opaque in-memory objects tied to the same full file path, XPath, file length, creation time, and last-write time. If these change, restart the query; metadata checks cannot detect all possible replacements or modifications. Do not modify the source file during paging. The final-page check runs an additional Windows query when a page is full. Temporary bookmark files are created in the system temporary directory and removed after each request; failures and cancellation are surfaced to the caller. The WPF interface loads 5,000 events at a time and offers a Load older events button when another page is available.
