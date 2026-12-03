using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.Models;
using Color = UnityEngine.Color;
using UnityEngine;

namespace MonsterSanctuaryAP.ArchipelagoClient
{
    internal class ItemHistoryEntry
    {
        public string Text { get; set; }
        public float Timer { get; set; } = 0;
        public float Alpha { get; set; } = 1;
    }

    public enum ItemTransferType
    {
        Acquired,
        Received,
        Sent
    }

    public enum ItemClassification
    {
        Normal,
        Progression,
        Useful,
        Trap
    }

    public class ItemTransferNotification
    {
        public string PlayerName { get; set; }
        public string ItemName { get; set; }
        public ItemClassification Classification { get; set; }
        public ItemTransferType Action { get; set; }
    }

    public static class Colors
    {
        public static string Self => "00ff00";
        public static string OtherPlayer => "ffcc00";

        private static readonly Dictionary<ItemClassification, string> ItemColors = new()
        {
            { ItemClassification.Normal, "ffffff" },
            { ItemClassification.Progression, "ff6600" },
            { ItemClassification.Useful, "00ccff" },
            { ItemClassification.Trap, "ff4444" },
        };

        public static string GetItemColor(ItemClassification classification)
        {
            return ItemColors.TryGetValue(classification, out var color) ? color : "ffffff";
        }
    }

    public class ArchipelagoUI : MonoBehaviour
    {
        public int MaxItemHistory = 10;
        public int FontSize = 20;
        public int X = 16;
        public int Y = 50;
        public int Width = 300;
        public int OutlineOffset = 1;
        public bool DrawBox = true;
        public bool FadeOutEntries = true;
        public float FadeOutAfterSeconds = 8f;
        public float FadeOutTime = 2f;

        private GUIStyle _style;
        private readonly List<ItemHistoryEntry> _itemHistory = new();

        private bool _lastKnownConnectionToAp = false;
        private bool _connecting;
        private bool _userDisconnected;
        private string _connHost = "";
        private string _connPort = "38281";
        private string _connSlot = "";
        private string _connPassword = "";

        public void Awake()
        {
            _style = new() { richText = true };
            _style.normal.textColor = Color.white;

            // Both events are raised on the main thread (see ApState / MainThread),
            // so the history list is never modified while OnGUI draws it.
            // Items are announced when they are actually given (not when the server
            // replays them on reconnect), so each shows up once.
            ItemGranter.ItemApplied += OnItemReceived;
            ApState.ItemSent += OnItemSent;
            ApState.DeathReceived += OnDeathReceived;
        }

        private void OnDeathReceived(string source, string cause)
        {
            string who = string.IsNullOrEmpty(source) ? "Someone" : source;
            AddLine($"<color=#ff4444ff>DeathLink:</color> {who} {(string.IsNullOrEmpty(cause) ? "died" : cause)}");
        }

        public void AddLine(string text)
        {
            _itemHistory.Insert(0, new ItemHistoryEntry { Text = text });
            if (_itemHistory.Count > MaxItemHistory)
                _itemHistory.RemoveRange(MaxItemHistory, _itemHistory.Count - MaxItemHistory);
        }

        private void OnDestroy()
        {
            ItemGranter.ItemApplied -= OnItemReceived;
            ApState.ItemSent -= OnItemSent;
            ApState.DeathReceived -= OnDeathReceived;
        }

        private static ItemClassification Classify(ItemFlags flags)
        {
            // Flags combine (e.g. Advancement | NeverExclude), so test bits.
            if ((flags & ItemFlags.Trap) != 0) return ItemClassification.Trap;
            if ((flags & ItemFlags.Advancement) != 0) return ItemClassification.Progression;
            if ((flags & ItemFlags.NeverExclude) != 0) return ItemClassification.Useful;
            return ItemClassification.Normal;
        }

        private void OnItemSent(ItemInfo item, string receiver)
        {
            AddItemToHistory(new ItemTransferNotification
            {
                PlayerName = receiver,
                ItemName = item?.ItemDisplayName ?? item?.ItemName ?? "an item",
                Classification = Classify(item?.Flags ?? ItemFlags.None),
                Action = ItemTransferType.Sent
            });
        }

        private void OnItemReceived(ItemInfo item)
        {
            if (item == null || !ApState.Authenticated) return;
            bool isOwnItem = item.Player != null && item.Player.Slot == ApState.Slot;
            var classification = Classify(item.Flags);

            if (isOwnItem)
            {
                AddItemToHistory(new ItemTransferNotification
                {
                    PlayerName = item.Player.Name,
                    ItemName = item.ItemName,
                    Classification = classification,
                    Action = ItemTransferType.Acquired
                });
            }
            else
            {
                AddItemToHistory(new ItemTransferNotification
                {
                    PlayerName = item.Player.Name,
                    ItemName = item.ItemName,
                    Classification = classification,
                    Action = ItemTransferType.Received
                });
            }
        }

        public void Update()
        {
            if (!FadeOutEntries)
                return;

            List<ItemHistoryEntry> toRemove = new();

            foreach (ItemHistoryEntry entry in _itemHistory)
            {
                entry.Timer += Time.deltaTime;

                if (entry.Timer < FadeOutAfterSeconds)
                    continue;

                entry.Alpha = Mathf.Lerp(1, 0, (entry.Timer - FadeOutAfterSeconds) / FadeOutTime);

                var hex = FloatToHex(entry.Alpha);
                entry.Text = Regex.Replace(entry.Text, @"(?<=color=#[0-9a-f]{6})[0-9a-f]{2}", hex);

                if (entry.Alpha <= 0)
                    toRemove.Add(entry);
            }

            foreach (var entry in toRemove)
                _itemHistory.Remove(entry);

            if (!_lastKnownConnectionToAp && ApState.IsConnected)
            {
                _lastKnownConnectionToAp = true;
            }
            else if (_lastKnownConnectionToAp && !ApState.IsConnected && _userDisconnected)
            {
                // The player chose to disconnect: no "connection lost" prompt.
                _lastKnownConnectionToAp = false;
                _userDisconnected = false;
            }
            else if (_lastKnownConnectionToAp && !ApState.IsConnected &&
                     GameStateManager.Instance != null && GameStateManager.Instance.IsExploring() &&
                     PopupController.Instance != null)
            {
                _lastKnownConnectionToAp = false;

                if (ApData.HasApDataFile())
                {
                    ShowDisconnectedMessageWithPromptToReconnect();
                }
                else
                {
                    ShowDisconnectedMessage();
                }
            }
        }

        private void ShowDisconnectedMessageWithPromptToReconnect()
        {
            PopupController.Instance.ShowRequest(
                "Disconnected",
                "Disconnected from Archipelago server. Attempt to reconnect?",
                () => ApState.ConnectAsync(
                    ApData.CurrentFile.ConnectionInfo.HostName,
                    ApData.CurrentFile.ConnectionInfo.SlotName,
                    ApData.CurrentFile.ConnectionInfo.Password,
                    ok =>
                    {
                        if (!ok) StartCoroutine(DelayedAction(0.25f, ShowFailedToReconnectMessage));
                    }));
        }

        private void ShowFailedToReconnectMessage()
        {
            PopupController.Instance.ShowMessage(
                "Disconnect",
                "Failed to reconnect to the Archipelago server." +
                (string.IsNullOrEmpty(ApState.LastError) ? "" : "\n" + ApState.LastError));
        }

        private void ShowDisconnectedMessage()
        {
            PopupController.Instance.ShowMessage(
                "Disconnect",
                "Disconnected from Archipelago server. It is recommended to exit to the menu and reconnect.");
        }

        private string FloatToHex(float f)
        {
            int val = (int)(f * 255);
            return val.ToString("X2").ToLower();
        }

        public void AddItemToHistory(ItemTransferNotification itemTransfer)
        {
            var entry = new ItemHistoryEntry()
            {
                Text = GetEntryText(itemTransfer.PlayerName, itemTransfer.ItemName, itemTransfer.Classification, itemTransfer.Action)
            };

            if (string.IsNullOrEmpty(entry.Text))
                return;

            _itemHistory.Insert(0, entry);
            if (_itemHistory.Count > MaxItemHistory)
            {
                _itemHistory.RemoveRange(MaxItemHistory, _itemHistory.Count() - MaxItemHistory);
            }
        }

        private string GetEntryText(string playerName, string itemName, ItemClassification classification, ItemTransferType action)
        {
            var itemColor = Colors.GetItemColor(classification);
            if (action == ItemTransferType.Acquired)
            {
                return $"<color=#{Colors.Self}ff>You</color> found your <color=#{itemColor}ff>{itemName}</color>";
            }
            else if (action == ItemTransferType.Received)
            {
                return $"<color=#{Colors.OtherPlayer}ff>{playerName}</color> sent you <color=#{itemColor}ff>{itemName}</color>";
            }
            else if (action == ItemTransferType.Sent)
            {
                return $"<color=#{Colors.Self}ff>You</color> sent <color=#{itemColor}ff>{itemName}</color> to <color=#{Colors.OtherPlayer}ff>{playerName}</color>";
            }

            return "";
        }

        void OnGUI()
        {
            int y = DisplayConnectionInfo();
            DisplayItemHistory(y);
        }

        private int DisplayConnectionInfo()
        {
            string status;
            float boxWidth = 220;

            if (ApState.IsConnecting)
            {
                status = "Connecting...";
            }
            else if (ApState.IsConnected && ApState.Authenticated)
            {
                string slotName = ApState.Session.Players.GetPlayerName(ApState.Slot) ?? ApData.CurrentFile.ConnectionInfo.SlotName;
                status = $"Archipelago: {slotName}";
                // The seed was made with plugins this game does not have (or other versions).
                if (Plugins.PluginManager.Mismatches.Count > 0)
                    status += "  -  plugin mismatch: " + string.Join("; ", Plugins.PluginManager.Mismatches.ToArray());
                boxWidth = Mathf.Max(220, 40 + 9 * status.Length);
            }
            else if (ApState.Authenticated)
            {
                status = "Connection lost - click to reconnect";
                boxWidth = 300;
            }
            else if (!string.IsNullOrEmpty(ApState.LastError))
            {
                status = "Connection failed - click to retry";
                boxWidth = 300;
            }
            else
            {
                status = "Not connected - click to connect";
            }

            var oldColor = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.5f);
            GUI.Box(new Rect(12, 12, boxWidth, 24), "");
            GUI.color = oldColor;

            _style.normal.textColor = ApState.Authenticated && Plugins.PluginManager.Mismatches.Count > 0 ? Color.yellow : Color.white;
            _style.fontSize = 16;

            if (GUI.Button(new Rect(16, 16, boxWidth - 8, 20), status, _style) &&
                PopupController.Instance != null && UIController.Instance != null)
            {
                if (ApState.IsConnected)
                {
                    PopupController.Instance.ShowRequest(
                        "Disconnect",
                        "Disconnect from Archipelago?",
                        () => { _userDisconnected = true; ApState.Disconnect(); },
                        null);
                }
                else if (!_connecting && !ApState.IsConnecting)
                {
                    BeginConnectionFlow();
                }
            }

            return 40;
        }

        // While the connection prompts are up, the menu (or player) underneath must
        // not react to input: lock the title screen's menus, or freeze the player.
        private bool _backgroundLocked;
        private bool _frozePlayer;

        private void SetBackgroundLocked(bool locked)
        {
            if (_backgroundLocked == locked) return;
            _backgroundLocked = locked;
            var mainMenu = FindObjectOfType<MainMenu>();
            if (mainMenu != null && mainMenu.gameObject.activeInHierarchy)
            {
                mainMenu.MenuList?.SetLocked(locked);
                mainMenu.MenuListBottom?.SetLocked(locked);
            }
            if (locked && GameStateManager.Instance != null && GameStateManager.Instance.IsExploring())
            {
                GameStateManager.Instance.StartCinematic(this);
                _frozePlayer = true;
            }
            else if (!locked && _frozePlayer)
            {
                GameStateManager.Instance?.EndCinematic(this);
                _frozePlayer = false;
            }
        }

        private void EndConnectionFlow()
        {
            _connecting = false;
            SetBackgroundLocked(false);
        }

        private void BeginConnectionFlow()
        {
            _connecting = true;
            SetBackgroundLocked(true);
            // Start from the last connection (or the BepInEx config file, which
            // also allows host names longer than the in-game 20-character box).
            string saved = ApData.CurrentFile.ConnectionInfo.HostName;
            if (string.IsNullOrEmpty(saved)) saved = MonsterSanctuaryAPPlugin.CfgHost?.Value ?? "";
            SplitHost(saved, out _connHost, out _connPort);
            _connSlot = ApData.CurrentFile.ConnectionInfo.SlotName;
            if (string.IsNullOrEmpty(_connSlot)) _connSlot = MonsterSanctuaryAPPlugin.CfgSlot?.Value ?? "";
            _connPassword = ApData.CurrentFile.ConnectionInfo.Password;
            if (string.IsNullOrEmpty(_connPassword)) _connPassword = MonsterSanctuaryAPPlugin.CfgPassword?.Value ?? "";
            this.StartCoroutine(DelayedAction(0.25f, PromptForHost));
        }

        private static void SplitHost(string address, out string host, out string port)
        {
            host = (address ?? "").Trim();
            port = "38281";
            int colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host.Substring(colon + 1), out _))
            {
                port = host.Substring(colon + 1);
                host = host.Substring(0, colon);
            }
        }

        private void PromptForHost()
        {
            UIController.Instance.NameMenu.Open(
                "Enter Archipelago host address",
                string.IsNullOrEmpty(_connHost) ? "archipelago.gg" : _connHost,
                (string host) =>
                {
                    // Accept "host:port" typed into the host box.
                    SplitHost(host, out _connHost, out string typedPort);
                    if (host != null && host.Contains(":")) _connPort = typedPort;
                    this.StartCoroutine(DelayedAction(0.25f, PromptForPort));
                },
                EndConnectionFlow,
                NameMenu.ENameType.MapMarker);
        }

        private void PromptForPort()
        {
            UIController.Instance.NameMenu.Open(
                "Enter port number",
                _connPort,
                (string port) =>
                {
                    _connPort = port;
                    this.StartCoroutine(DelayedAction(0.25f, PromptForSlot));
                },
                () => this.StartCoroutine(DelayedAction(0.25f, PromptForHost)),
                NameMenu.ENameType.MapMarker);
        }

        private void PromptForSlot()
        {
            UIController.Instance.NameMenu.Open(
                "Enter your slot name",
                _connSlot,
                (string slot) =>
                {
                    _connSlot = slot;
                    this.StartCoroutine(DelayedAction(0.25f, PromptForPassword));
                },
                () => this.StartCoroutine(DelayedAction(0.25f, PromptForPort)),
                NameMenu.ENameType.MapMarker);
        }

        private void PromptForPassword()
        {
            UIController.Instance.NameMenu.Open(
                "Enter password (leave blank for none)",
                _connPassword,
                (string password) =>
                {
                    _connPassword = password;
                    this.StartCoroutine(DelayedAction(0.25f, ConfirmConnection));
                },
                () => this.StartCoroutine(DelayedAction(0.25f, PromptForSlot)),
                NameMenu.ENameType.MapMarker);
        }

        private void ConfirmConnection()
        {
            var fullAddress = $"{_connHost}:{_connPort}";
            PopupController.Instance.ShowRequest(
                "Confirm Connection",
                $"Host: {fullAddress}\nSlot: {_connSlot}\nPassword: {(string.IsNullOrEmpty(_connPassword) ? "(none)" : new string('*', _connPassword.Length))}",
                () => ConnectToArchipelago(fullAddress),
                () => this.StartCoroutine(DelayedAction(0.25f, PromptForHost)));
        }

        private void ConnectToArchipelago(string fullAddress)
        {
            ApData.CurrentFile.ConnectionInfo.HostName = fullAddress;
            ApData.CurrentFile.ConnectionInfo.SlotName = _connSlot;
            ApData.CurrentFile.ConnectionInfo.Password = _connPassword;
            ApData.Save();

            // Connect off the main thread so the game keeps running ("Connecting...").
            ApState.ConnectAsync(fullAddress, _connSlot, _connPassword, ok =>
            {
                if (ok)
                {
                    EndConnectionFlow();
                    return;
                }
                PopupController.Instance?.ShowMessage(
                    "Connection Failed",
                    "Failed to connect. Check your settings and try again." +
                    (string.IsNullOrEmpty(ApState.LastError) ? "" : "\n" + ApState.LastError),
                    EndConnectionFlow);
            });
        }

        private void DisplayItemHistory(int y)
        {
            _style.fontSize = FontSize;
            int height = FontSize * MaxItemHistory;

            if (DrawBox && _itemHistory.Count > 0)
            {
                var alpha = _itemHistory.Max(i => i.Alpha);
                var oldColor = GUI.color;
                GUI.color = new Color(0, 0, 0, alpha * 0.5f);
                GUI.Box(new Rect(X - 3, y + Y - 3, Width + 6, height + 6), "");
                GUI.color = oldColor;
            }

            foreach (var entry in _itemHistory)
            {
                var oldColor = GUI.color;
                GUI.color = new Color(1, 1, 1, entry.Alpha);
                _style.normal.textColor = new Color(1, 1, 1, entry.Alpha);

                DrawTextWithOutline(new Rect(X, y + Y, Width, height), entry.Text, _style, Color.black);

                GUI.color = oldColor;

                y += FontSize;
            }
        }

        private void DrawTextWithOutline(Rect position, string text, GUIStyle style, Color borderColor)
        {
            var backupStyle = style;

            if (OutlineOffset > 0)
            {
                var borderText = Regex.Replace(text, @"\<color=#[0-9a-f]+\>", "");
                borderText = Regex.Replace(borderText, @"\<\/color\>", "");

                var oldColor = style.normal.textColor;
                style.normal.textColor = borderColor;

                position.x -= OutlineOffset;
                GUI.Label(position, borderText, style);
                position.x += (OutlineOffset * 2);
                GUI.Label(position, borderText, style);
                position.x -= OutlineOffset;

                position.y -= OutlineOffset;
                GUI.Label(position, borderText, style);
                position.y += (OutlineOffset * 2);
                GUI.Label(position, borderText, style);
                position.y -= OutlineOffset;

                style.normal.textColor = oldColor;
            }

            GUI.Label(position, text, style);
            style = backupStyle;
        }

        private static System.Collections.IEnumerator DelayedAction(float delay, System.Action callback)
        {
            yield return new WaitForSeconds(delay);
            callback?.Invoke();
        }
    }
}
