using EventLogParser.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace EventLogParser
{
    public class EventLogParser
    {
        private readonly XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";

        public async Task<List<EventItem>> ReadEventsAsync(
            string evtxPath,
            string xpath,
            int maxEvents = int.MaxValue,
            CancellationToken cancellationToken = default(CancellationToken)
        )
        {
            if (maxEvents < 0)
                throw new ArgumentOutOfRangeException(nameof(maxEvents));

            cancellationToken.ThrowIfCancellationRequested();
            var result = new List<EventItem>(Math.Min(maxEvents, 1024));
            if (maxEvents == 0)
                return result;

            var psi = new ProcessStartInfo
            {
                FileName = "wevtutil.exe",
                Arguments = $"qe \"{evtxPath}\" /lf:true /q:\"{xpath}\" /f:xml /rd:true /c:{maxEvents}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (var process = Process.Start(psi))
            {
                using (var reader = process.StandardOutput)
                {
                    string xml = reader.ReadToEnd();

                    var doc = XDocument.Parse("<Events>" + xml + "</Events>");

                    foreach (var ev in doc.Root.Elements(ns + "Event"))
                    {
                        var system = ev.Element(ns + "System");
                        var eventData = ev.Element(ns + "EventData");

                        var item = new EventItem
                        {
                            TimeCreated = DateTime.Parse(system.Element(ns + "TimeCreated").Attribute("SystemTime").Value),
                            Source = system.Element(ns + "Provider").Attribute("Name").Value,
                            EventId = system.Element(ns + "EventID").Value,
                            RecordId = (long?)system.Element(ns + "EventRecordID"),
                            Level = new EventLevel((EventSeverity)Convert.ToInt32(system.Element(ns + "Level")?.Value)),
                            EventData = ExtractEventData(eventData)
                        };

                        result.Add(item);
                    }
                }

                await WaitForExitAsync(process, cancellationToken);
            }

            var sorted = result.OrderByDescending(e => e.TimeCreated).ToList();

            return sorted;
        }

        public Task<EventPage> ReadPageAsync(string evtxPath, string xpath, int pageSize = 5000,
            EventContinuation continuation = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(evtxPath)) throw new ArgumentException("A log file path is required.", nameof(evtxPath));
            ValidatePageArguments(xpath, pageSize, cancellationToken);
            return Task.Run(() => ReadPage(evtxPath, xpath, pageSize, continuation, true, cancellationToken), cancellationToken);
        }

        public Task<EventPage> ReadLogPageAsync(string logName, string xpath, int pageSize = 5000,
            EventContinuation continuation = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            string supportedLogName = NormalizeLogName(logName);
            ValidatePageArguments(xpath, pageSize, cancellationToken);
            return Task.Run(() => ReadPage(supportedLogName, xpath, pageSize, continuation, false, cancellationToken), cancellationToken);
        }

        private static void ValidatePageArguments(string xpath, int pageSize, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(xpath)) throw new ArgumentException("An XPath query is required.", nameof(xpath));
            if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
            cancellationToken.ThrowIfCancellationRequested();
        }

        private static string NormalizeLogName(string logName)
        {
            if (string.Equals(logName, "Application", StringComparison.OrdinalIgnoreCase)) return "Application";
            if (string.Equals(logName, "System", StringComparison.OrdinalIgnoreCase)) return "System";
            throw new ArgumentException("Only the Application and System computer logs are supported.", nameof(logName));
        }

        private EventPage ReadPage(string source, string xpath, int pageSize, EventContinuation continuation, bool isFile, CancellationToken cancellationToken)
        {
            string sourceName = isFile ? Path.GetFullPath(source) : NormalizeLogName(source);
            FileInfo info = isFile ? new FileInfo(sourceName) : null;
            if (isFile && !info.Exists) throw new FileNotFoundException("Event log file not found.", sourceName);
            long length = isFile ? info.Length : 0;
            DateTime lastWrite = isFile ? info.LastWriteTimeUtc : DateTime.MinValue;
            DateTime creation = isFile ? info.CreationTimeUtc : DateTime.MinValue;
            if (continuation != null && (continuation.IsFile != isFile ||
                !string.Equals(sourceName, continuation.Path, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(xpath, continuation.XPath, StringComparison.Ordinal) ||
                (isFile && (length != continuation.Length || lastWrite != continuation.LastWriteTimeUtc || creation != continuation.CreationTimeUtc))))
                throw new InvalidOperationException("The continuation does not match the event source or query, or the event log file has changed.");

            string inputBookmark = null;
            string outputBookmark = null;
            try
            {
                if (continuation != null)
                {
                    inputBookmark = Path.GetTempFileName();
                    File.WriteAllText(inputBookmark, continuation.Bookmark);
                }
                outputBookmark = Path.GetTempFileName();
                List<EventItem> events = QueryPage(sourceName, xpath, pageSize, inputBookmark, outputBookmark, isFile, cancellationToken);
                EventContinuation next = null;
                if (events.Count == pageSize)
                {
                    string bookmark = File.ReadAllText(outputBookmark);
                    if (string.IsNullOrWhiteSpace(bookmark)) throw new InvalidDataException("The event query did not produce a bookmark.");
                    if (QueryPage(sourceName, xpath, 1, outputBookmark, null, isFile, cancellationToken).Count != 0)
                        next = new EventContinuation(sourceName, xpath, length, lastWrite, creation, bookmark, isFile);
                }
                if (isFile)
                {
                    info.Refresh();
                    if (!info.Exists || info.Length != length || info.LastWriteTimeUtc != lastWrite || info.CreationTimeUtc != creation)
                        throw new InvalidOperationException("The event log file changed while reading a page.");
                }
                return new EventPage(events.AsReadOnly(), next);
            }
            finally
            {
                try
                {
                    if (inputBookmark != null) File.Delete(inputBookmark);
                }
                finally
                {
                    if (outputBookmark != null) File.Delete(outputBookmark);
                }
            }
        }

        private List<EventItem> QueryPage(string source, string xpath, int count, string inputBookmark, string outputBookmark, bool isFile, CancellationToken cancellationToken)
        {
            string arguments = "qe " + QuoteArgument(source) + (isFile ? " /lf:true" : string.Empty) + " /rd:true /f:xml /e:Events /q:" + QuoteArgument(xpath) +
                " /c:" + count.ToString(CultureInfo.InvariantCulture);
            if (inputBookmark != null) arguments += " /bm:" + QuoteArgument(inputBookmark);
            if (outputBookmark != null) arguments += " /sbm:" + QuoteArgument(outputBookmark);
            var start = new ProcessStartInfo("wevtutil.exe", arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            cancellationToken.ThrowIfCancellationRequested();
            using (var process = Process.Start(start))
            using (cancellationToken.Register(() => { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }))
            {
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                var events = new List<EventItem>(Math.Min(count, 1024));
                Exception readError = null;
                try
                {
                    using (var reader = XmlReader.Create(process.StandardOutput, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                    {
                        while (reader.Read())
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Event" || reader.NamespaceURI != ns.NamespaceName) continue;
                            using (var subtree = reader.ReadSubtree())
                            {
                                XElement ev = XElement.Load(subtree);
                                XElement system = ev.Element(ns + "System");
                                events.Add(new EventItem
                                {
                                    TimeCreated = DateTime.Parse(system.Element(ns + "TimeCreated").Attribute("SystemTime").Value),
                                    Source = system.Element(ns + "Provider").Attribute("Name").Value,
                                    EventId = system.Element(ns + "EventID").Value,
                                    RecordId = (long?)system.Element(ns + "EventRecordID"),
                                    Level = new EventLevel((EventSeverity)Convert.ToInt32(system.Element(ns + "Level")?.Value)),
                                    EventData = ExtractEventData(ev.Element(ns + "EventData"))
                                });
                            }
                        }
                    }
                }
                catch (Exception) when (cancellationToken.IsCancellationRequested)
                {
                    process.WaitForExit();
                    cancellationToken.ThrowIfCancellationRequested();
                    throw;
                }
                catch (Exception ex) when (ex is XmlException || ex is InvalidOperationException || ex is NullReferenceException || ex is FormatException || ex is OverflowException)
                {
                    readError = ex;
                    try { if (!process.HasExited) process.Kill(); }
                    catch (InvalidOperationException) { if (!process.HasExited) throw; }
                }
                process.WaitForExit();
                string error = errorTask.GetAwaiter().GetResult();
                cancellationToken.ThrowIfCancellationRequested();
                if (process.ExitCode != 0) throw new InvalidOperationException("Windows event query failed (exit code " + process.ExitCode + "): " + error, readError);
                if (readError != null) throw new InvalidDataException("The Windows event query produced invalid event XML.", readError);
                return events;
            }
        }

        private static string QuoteArgument(string value)
        {
            var result = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char character in value)
            {
                if (character == '\\') { backslashes++; continue; }
                if (character == '"')
                {
                    result.Append('\\', backslashes * 2 + 1);
                    result.Append('"');
                }
                else
                {
                    result.Append('\\', backslashes);
                    result.Append(character);
                }
                backslashes = 0;
            }
            result.Append('\\', backslashes * 2);
            return result.Append('"').ToString();
        }

        private Dictionary<string, string> ExtractEventData(XElement eventData)
        {
            Dictionary<string, string> data = new Dictionary<string, string>();

            if (eventData != null)
            {
                foreach (var d in eventData.Elements(ns + "Data"))
                {
                    string name = d.Attribute("Name")?.Value;
                    string value = d.Value;

                    // Some Data elements have no Name attribute
                    if (string.IsNullOrEmpty(name))
                        name = $"Data{data.Count}";

                    data[name] = value;
                }
            }

            return data;
        }

        private Task WaitForExitAsync(Process process, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<object>();

            process.Exited += (s, e) => tcs.TrySetResult(null);
            process.EnableRaisingEvents = true;

            if (process.HasExited)
                tcs.TrySetResult(null);

            cancellationToken.Register(() => tcs.TrySetCanceled());

            return tcs.Task;
        }
    }
}
