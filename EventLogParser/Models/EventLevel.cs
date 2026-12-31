using System.Collections.Generic;

namespace EventLogParser.Models
{
    public enum EventSeverity
    {
        Critical = 1,
        Error = 2,
        Warning = 3,
        Information = 4,
        Verbose = 5
    }

    public class EventLevel
    {
        public EventSeverity Id { get; }
        public string Name { get; }

        private static Dictionary<EventSeverity, string> severities = new Dictionary<EventSeverity, string>
        {
            { EventSeverity.Critical, "Critical"},
            { EventSeverity.Error, "Error" },
            { EventSeverity.Warning, "Warning"},
            { EventSeverity.Information, "Information" },
            { EventSeverity.Verbose, "Verbose" }
        };

        public EventLevel(EventSeverity id)
        {
            Id = id;
            if (severities.ContainsKey(Id))
            {
                Name = severities[Id];
            }
        }
    }
}
