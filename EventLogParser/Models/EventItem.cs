using System;
using System.Collections.Generic;

namespace EventLogParser.Models
{
    public sealed class EventPage
    {
        internal EventPage(IReadOnlyList<EventItem> events, EventContinuation continuation)
        {
            Events = events;
            Continuation = continuation;
        }

        public IReadOnlyList<EventItem> Events { get; }
        public EventContinuation Continuation { get; }
    }

    public sealed class EventContinuation
    {
        internal EventContinuation(string path, string xpath, long length, DateTime lastWriteTimeUtc, DateTime creationTimeUtc, string bookmark, bool isFile)
        {
            Path = path;
            XPath = xpath;
            Length = length;
            LastWriteTimeUtc = lastWriteTimeUtc;
            CreationTimeUtc = creationTimeUtc;
            Bookmark = bookmark;
            IsFile = isFile;
        }

        internal string Path { get; }
        internal string XPath { get; }
        internal long Length { get; }
        internal DateTime LastWriteTimeUtc { get; }
        internal DateTime CreationTimeUtc { get; }
        internal string Bookmark { get; }
        internal bool IsFile { get; }
    }

    public class EventItem
    {
        public DateTime TimeCreated { get; set; }
        public string Source { get; set; }
        public string EventId { get; set; }
        public long? RecordId { get; set; }
        public EventLevel Level { get; set; }

        public Dictionary<string, string> EventData { get; set; }
    }
}
