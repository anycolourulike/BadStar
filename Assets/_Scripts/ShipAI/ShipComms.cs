using System;
using System.Collections.Generic;
using UnityEngine;
using Rambler.Crew.Battle;

namespace Rambler.Ship
{
    public enum CommsLevel { Info, Warning, Critical }

    //One message from the ship's AI
    public class CommsMessage
    {
        public string text;
        public CommsLevel level;
        public ShipFaction voice;   //Player = our ship's friendly AI, Hostile = the enemy ship's brain
        public float time;          //Time.timeSinceLevelLoad when sent
        public bool read;
    }

    //The ship AI's messages to the player. Anything can Send one; the HUD's comms button (ShipCommsUI) flashes until the
    //player taps it and reads the log. The voice follows ShipAI.Controller: friendly once the ship is ours (ShipBattle
    //hands it over at the start), hostile while it still works against us.
    public static class ShipComms
    {
        public const int MaxMessages = 40;
        static readonly List<CommsMessage> messages = new List<CommsMessage>();

        public static event Action<CommsMessage> Sent;
        public static event Action Changed; //Read state or the list changed

        public static IReadOnlyList<CommsMessage> Messages => messages; //Oldest first

        public static ShipFaction Voice => ShipAI.Instance != null ? ShipAI.Instance.Controller : ShipFaction.Player;
        public static bool Hostile => Voice == ShipFaction.Hostile;

        public static string SpeakerName
        {
            get
            {
                if (Hostile) return "HOSTILE SHIP AI";
                var b = ShipBattle.Instance;
                return b != null && !string.IsNullOrEmpty(b.ShipName) ? b.ShipName.ToUpperInvariant() + " AI" : "SHIP AI";
            }
        }

        public static void Send(string text, CommsLevel level = CommsLevel.Info)
        {
            if (string.IsNullOrEmpty(text)) return;
            var m = new CommsMessage { text = text, level = level, voice = Voice, time = Time.timeSinceLevelLoad };
            messages.Add(m);
            if (messages.Count > MaxMessages) messages.RemoveAt(0);
            Sent?.Invoke(m);
            Changed?.Invoke();
        }

        public static int Unread
        {
            get { int n = 0; foreach (var m in messages) if (!m.read) n++; return n; }
        }

        //The most urgent unread message's level, or null when everything has been read
        public static CommsLevel? UnreadLevel
        {
            get
            {
                CommsLevel? top = null;
                foreach (var m in messages)
                    if (!m.read && (!top.HasValue || m.level > top.Value)) top = m.level;
                return top;
            }
        }

        public static void MarkAllRead()
        {
            bool any = false;
            foreach (var m in messages) if (!m.read) { m.read = true; any = true; }
            if (any) Changed?.Invoke();
        }

        //A new level starts with an empty log
        public static void Clear()
        {
            messages.Clear();
            Changed?.Invoke();
        }

        public static Color ColorFor(CommsLevel level) =>
            level == CommsLevel.Critical ? new Color(0.95f, 0.28f, 0.22f) :
            level == CommsLevel.Warning ? new Color(0.98f, 0.68f, 0.2f) :
            new Color(0.45f, 0.75f, 1f);

        public static Color ColorFor(ShipFaction voice) => voice == ShipFaction.Hostile ? new Color(0.9f, 0.25f, 0.25f) : new Color(0.35f, 0.75f, 1f);
    }
}
