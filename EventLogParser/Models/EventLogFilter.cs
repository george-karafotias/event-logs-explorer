using EventLogParser.Models;
using System;
using System.Collections.Generic;

namespace EventLogParser
{
    public class EventLogFilter
    {
        public List<EventLevel> Severities { get; set; } = new List<EventLevel>();
        public List<string> Providers { get; set; } = new List<string>();
        public List<int> EventIds { get; set; } = new List<int>();
        public DateTime? StartTime { get; set; }
        public DateTime? EndTime { get; set; }

        public void AddProvider(string provider)
        {
            Providers.Add(provider);
        }

        public void AddEventId(int eventId)
        {
            EventIds.Add(eventId);
        }
    }

}
