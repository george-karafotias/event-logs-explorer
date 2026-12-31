using EventLogParser.Models;
using System.Collections.Generic;
using System.Linq;
using System.Security;

namespace EventLogParser
{
    public static class EventLogXPathBuilder
    {
        private const string LEVEL = "Level=";

        public static string BuildXPath(EventLogFilter filter)
        {
            var conditions = new List<string>();

            // Severity
            if (filter.Severities.Any())
            {
                var sevConditions = filter.Severities.Select(s => LEVEL + (int)s.Id);
                conditions.Add($"({string.Join(" or ", sevConditions)})");
            }

            // Provider keyword
            if (filter.Providers != null && filter.Providers.Count > 0)
            {
                string providerCondition = "Provider[" + string.Join(" or ", filter.Providers.Select(p => $"@Name='{p}'")) + "]";
                conditions.Add(providerCondition);
            }

            // Event IDs
            if (filter.EventIds.Any())
            {
                string ids = string.Join(" or ", filter.EventIds.Select(id => $"EventID={id}"));
                conditions.Add($"({ids})");
            }

            // Time range
            if (filter.StartTime.HasValue)
            {
                string start = filter.StartTime.Value.ToString("o"); // ISO 8601
                conditions.Add($"TimeCreated[@SystemTime>='{start}']");
            }
            if (filter.EndTime.HasValue)
            {
                string end = filter.EndTime.Value.ToString("o");
                conditions.Add($"TimeCreated[@SystemTime<='{end}']");
            }

            if (!conditions.Any())
                return "*"; // no filter

            return $"*[System[{string.Join(" and ", conditions)}]]";
        }
    }

}
