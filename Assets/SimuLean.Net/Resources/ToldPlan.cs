using System;
using System.Collections.Generic;

namespace SimuLean.Resources
{
    /// <summary>What is left to do of a team's last plan, in words, for whoever shows it (<see cref="IPlanningReport.Told"/>): a
    /// reading of the instant it is asked for, kept by nobody.</summary>
    public sealed class ToldPlan
    {
        /// <summary>The steps of each member that are written out; the rest are counted (<see cref="ToldMember.More"/>).</summary>
        public const int StepsShown = 5;

        /// <summary>When it was made (NaN: there is none), how good the planner says it is, and when it takes effect (NaN: it has).</summary>
        public double MadeAt { get; internal set; } = double.NaN;
        public string Status { get; internal set; }
        public double TakesEffectAt { get; internal set; } = double.NaN;
        /// <summary>When the planner was asked again and had no plan, if that was its last answer (NaN otherwise).</summary>
        public double NoPlanAt { get; internal set; } = double.NaN;
        /// <summary>The members it gives work to, in its order.</summary>
        public List<ToldMember> Members { get; } = new List<ToldMember>();
    }

    /// <summary>What a plan has a member do next.</summary>
    public sealed class ToldMember
    {
        public string Name { get; internal set; }
        /// <summary>Its next steps in order, a task or the tasks of a round each, without those that are over: <c>T4 Part #12: inA → out</c>.</summary>
        public List<string> Next { get; } = new List<string>();
        /// <summary>How many steps come after those.</summary>
        public int More { get; internal set; }

        /// <summary>The steps from <paramref name="first"/> on as one text ("" when there are none).</summary>
        public string Text(int first = 0)
        {
            string text = first < Next.Count ? string.Join(", ", Next.GetRange(first, Next.Count - first)) : "";
            return More > 0 ? text + (text.Length > 0 ? " and " : "") + More + " more" : text;
        }
    }

    /// <summary>What is known of a request that waits, for the diagnosis and the views: the planner that keeps it, and when its
    /// destination opens. The second is no reason of the wait: the team may bring the load before.</summary>
    public static class RequestWait
    {
        /// <summary>The planner whose last plan left the request for later (null: none did).</summary>
        public static string KeptBy(ResourceDispatcher team, ResourceRequest request)
            => team.Planning != null && team.Planning.LeftOut(request) ? team.Planning.Name : null;

        /// <summary>How many waiting requests of <paramref name="team"/> its planner keeps (<see cref="KeptBy"/>).</summary>
        public static int Kept(ResourceDispatcher team)
        {
            int n = 0;
            if (team.Planning != null)
                foreach (var e in team.Requests.Entries)
                    if (e.Value is ResourceRequest r && r.State == RequestState.Pending && team.Planning.LeftOut(r)) n++;
            return n;
        }

        /// <summary>When the place its load goes to starts to take it (NaN: it does already, or always).</summary>
        public static double OpensAt(ResourceRequest request, double now) => request.NotBefore > now ? request.NotBefore : double.NaN;

        /// <summary>The waiting requests of the teams with a planner that <paramref name="which"/> holds of.</summary>
        public static IEnumerable<KeyValuePair<ResourceDispatcher, ResourceRequest>> OfPlannedTeams(SimContext context, Func<ResourceRequest, bool> which)
        {
            if (context == null) yield break;
            foreach (string name in context.TeamNames)
            {
                var team = context.FindTeam(name);
                if (team?.Planning == null) continue;
                foreach (var e in team.Requests.Entries)
                    if (e.Value is ResourceRequest r && r.State == RequestState.Pending && which(r)) yield return new KeyValuePair<ResourceDispatcher, ResourceRequest>(team, r);
            }
        }
    }
}
