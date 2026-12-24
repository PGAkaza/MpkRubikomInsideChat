using CorpChatApp.Modules.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Windows.Data;

namespace CorpChatApp.Modules
{
    public class PersonalCollection
    {
        private readonly ObservableCollection<Person> _people = new ObservableCollection<Person>();
        private readonly Dictionary<Guid, KnownClient> _clients = new Dictionary<Guid, KnownClient>();
        private readonly ConcurrentDictionary<Guid, ReachablePeer> _endpoints = new ConcurrentDictionary<Guid, ReachablePeer>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public ICollectionView VisiblePeople { get; }
        internal event Action AvailablePeersChanged;

        internal IEnumerable<Person> BroadcastPeers => _people.Where(person => PresenceController.IsBroadcastAvailable(person.Status));

        public PersonalCollection()
        {
            VisiblePeople = new ListCollectionView(_people);
            VisiblePeople.SortDescriptions.Add(new SortDescription(nameof(Person.FullName), ListSortDirection.Ascending));
        }

        internal void Observe(Guid id, string fullName, string position, IPEndPoint endpoint, PresenceStatus status, bool supportsFiles,
            bool supportsBroadcastFiles = false)
        {
            var client = FindOrAdd(new Person(id, fullName, position));
            client.LastSeen = _clock.Elapsed;
            if (status == PresenceStatus.Offline) _endpoints.TryRemove(id, out _);
            else _endpoints[id] = new ReachablePeer(endpoint, status, supportsFiles, supportsBroadcastFiles);
            if (client.Person.SetStatus(status))
                AvailablePeersChanged?.Invoke();
        }

        internal void Remember(Person person)
        {
            FindOrAdd(person);
        }

        internal ReachablePeer GetEndpoint(Guid id)
        {
            return _endpoints.TryGetValue(id, out var endpoint) ? endpoint : null;
        }

        internal void SetUnread(Guid id, int count)
        {
            if (_clients.TryGetValue(id, out var client)) client.Person.SetUnreadCount(count);
        }

        internal void RemoveInactive(TimeSpan timeout)
        {
            TimeSpan cutoff = _clock.Elapsed - timeout;
            foreach (var client in _clients.Values.Where(client => client.Person.IsOnline && client.LastSeen <= cutoff).ToArray())
                MarkOffline(client);
        }

        internal void ClearPresence()
        {
            _endpoints.Clear();
            bool changed = false;
            foreach (var client in _clients.Values)
                changed |= client.Person.SetStatus(PresenceStatus.Offline);
            if (changed) AvailablePeersChanged?.Invoke();
        }

        public void Search(string query)
        {
            string[] terms = (query ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0)
            {
                VisiblePeople.Filter = null;
                return;
            }

            var comparison = CultureInfo.CurrentCulture.CompareInfo;
            VisiblePeople.Filter = item =>
            {
                var person = (Person)item;
                string description = person.FullName + " " + person.Position;
                return terms.All(term => comparison.IndexOf(description, term, CompareOptions.IgnoreCase) >= 0);
            };
        }

        private KnownClient FindOrAdd(Person person)
        {
            if (_clients.TryGetValue(person.PeerId, out var client))
            {
                if (client.Person.UpdateProfile(person.FullName, person.Position))
                    VisiblePeople.Refresh();
                return client;
            }

            client = new KnownClient(person);
            _clients.Add(person.PeerId, client);
            _people.Add(person);
            return client;
        }

        private void MarkOffline(KnownClient client)
        {
            _endpoints.TryRemove(client.Person.PeerId, out _);
            if (client.Person.SetStatus(PresenceStatus.Offline))
                AvailablePeersChanged?.Invoke();
        }

        internal sealed class ReachablePeer
        {
            public ReachablePeer(IPEndPoint endpoint, PresenceStatus status, bool supportsFiles, bool supportsBroadcastFiles)
            {
                Endpoint = endpoint;
                Status = status;
                SupportsFiles = supportsFiles;
                SupportsBroadcastFiles = supportsBroadcastFiles;
            }

            public IPEndPoint Endpoint { get; }
            public PresenceStatus Status { get; }
            public bool SupportsFiles { get; }
            public bool SupportsBroadcastFiles { get; }
        }

        private sealed class KnownClient
        {
            public KnownClient(Person person)
            {
                Person = person;
            }

            public Person Person { get; }
            public TimeSpan LastSeen { get; set; }
        }
    }
}
