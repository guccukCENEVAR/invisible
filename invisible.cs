using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;

namespace WeaponInvisibilityPlugin;

public class WeaponInvisibility : BasePlugin
{
    public override string ModuleName => "Weapon Invisibility Plugin";
    public override string ModuleVersion => "1.1.1"; // Fix uygulandı
    public override string ModuleAuthor => "YourName";
    public override string ModuleDescription => "Allows players to hide their weapon models and radar icon.";

    private static readonly ConcurrentDictionary<ulong, PlayerData> _playerData = new();
    
    // Key olarak 'int' kullanıyoruz, bu yüzden player.Index'i cast etmemiz gerekecek
    private static readonly ConcurrentDictionary<int, bool> _hiddenRadarPlayers = new();

    public override void Load(bool hotReload)
    {
        RegisterListener<Listeners.CheckTransmit>(OnCheckTransmit);
        RegisterListener<Listeners.OnTick>(OnTick);
        
        Console.WriteLine($"[{ModuleName}] Plugin loaded successfully!");
        
        if (hotReload)
        {
            var players = Utilities.GetPlayers();
            foreach (var player in players)
            {
                if (player != null && player.IsValid && !player.IsBot && !player.IsHLTV)
                {
                    OnClientConnected(player);
                }
            }
        }
    }

    public override void Unload(bool hotReload)
    {
        RemoveListener<Listeners.CheckTransmit>(OnCheckTransmit);
        RemoveListener<Listeners.OnTick>(OnTick);
        
        _playerData.Clear();
        _hiddenRadarPlayers.Clear();
        
        Console.WriteLine($"[{ModuleName}] Plugin unloaded!");
    }

    private void OnTick()
    {
        foreach (var playerIndex in _hiddenRadarPlayers.Keys)
        {
            var player = Utilities.GetPlayerFromIndex(playerIndex);
            
            if (player != null && player.IsValid && player.PawnIsAlive && player.PlayerPawn.Value != null)
            {
                ForceHideRadar(player.PlayerPawn.Value);
            }
        }
    }

    private void ForceHideRadar(CCSPlayerPawn pawn)
    {
        if (pawn.EntitySpottedState.Spotted)
        {
            pawn.EntitySpottedState.Spotted = false;
            Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_entitySpottedState", Schema.GetSchemaOffset("EntitySpottedState_t", "m_bSpotted"));
        }

        var spotMask = pawn.EntitySpottedState.SpottedByMask;
        bool needsUpdate = false;
        
        for (int i = 0; i < spotMask.Length; i++)
        {
            if (spotMask[i] != 0)
            {
                spotMask[i] = 0;
                needsUpdate = true;
            }
        }

        if (needsUpdate)
        {
            Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_entitySpottedState", Schema.GetSchemaOffset("EntitySpottedState_t", "m_bSpottedByMask"));
        }
    }

    [ConsoleCommand("css_in", "Toggle weapon model and player invisibility")]
    [ConsoleCommand("in", "Toggle weapon model and player invisibility")]
    public void OnInCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (player == null || !player.IsValid || player.IsBot || player.IsHLTV)
            return;

        ulong steamId = player.SteamID;

        if (!_playerData.ContainsKey(steamId))
        {
            _playerData[steamId] = new PlayerData { SteamId = steamId, HideWeapons = false };
        }

        var data = _playerData[steamId];
        data.HideWeapons = !data.HideWeapons;

        if (data.HideWeapons)
        {
            ChangePlayerVisible(player, 0); 
            _hiddenRadarPlayers.TryAdd((int)player.Index, true);
            
            command.ReplyToCommand($"[Weapon Invisibility] Invisiblity mode: \x04ENABLED");
        }
        else
        {
            ChangePlayerVisible(player, 255);
            _hiddenRadarPlayers.TryRemove((int)player.Index, out _);
            
            command.ReplyToCommand($"[Weapon Invisibility] Invisiblity mode: \x02DISABLED");
        }
    }

    [GameEventHandler]
    public HookResult OnPlayerConnectFull(EventPlayerConnectFull @event, GameEventInfo info)
    {
        var player = @event.Userid;
        if (player != null && player.IsValid && !player.IsBot && !player.IsHLTV)
        {
            OnClientConnected(player);
        }
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        var player = @event.Userid;
        if (player != null && player.IsValid)
        {
            ulong steamId = player.SteamID;
            _playerData.TryRemove(steamId, out _);
            
            // HATA DÜZELTİLDİ: (int) cast işlemi eklendi
            _hiddenRadarPlayers.TryRemove((int)player.Index, out _);
        }
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnPlayerSpawn(EventPlayerSpawn @event, GameEventInfo info)
    {
        var player = @event.Userid;
        if (player != null && player.IsValid && !player.IsBot && !player.IsHLTV)
        {
            if (_playerData.TryGetValue(player.SteamID, out var data))
            {
                if (data.HideWeapons)
                {
                    Server.NextFrame(() => 
                    {
                        if (player.IsValid)
                        {
                            ChangePlayerVisible(player, 0);
                            _hiddenRadarPlayers.TryAdd((int)player.Index, true);
                        }
                    });
                }
            }
        }
        return HookResult.Continue;
    }

    private void OnClientConnected(CCSPlayerController player)
    {
        if (player == null || !player.IsValid || player.IsBot || player.IsHLTV)
            return;

        ulong steamId = player.SteamID;
        if (!_playerData.ContainsKey(steamId))
        {
            _playerData[steamId] = new PlayerData { SteamId = steamId, HideWeapons = false };
        }
    }

    private void OnCheckTransmit([CastFrom(typeof(nint))] CCheckTransmitInfoList infoList)
    {
        try
        {
            foreach (var (info, receiver) in infoList)
            {
                if (receiver == null || !receiver.IsValid) continue;

                // Görünmez oyuncuların silahlarını dinamik olarak kontrol et
                foreach (var (ownerSteamId, _) in _playerData)
                {
                    if (!_playerData.TryGetValue(ownerSteamId, out var data) || !data.HideWeapons)
                        continue;

                    // Receiver kendisi değilse silahları gizle
                    if (receiver.SteamID != ownerSteamId)
                    {
                        // Oyuncuyu bul ve mevcut silahlarını al
                        var players = Utilities.GetPlayers();
                        foreach (var player in players)
                        {
                            if (player != null && player.IsValid && player.SteamID == ownerSteamId && 
                                player.PlayerPawn?.Value?.WeaponServices != null)
                            {
                                foreach (var weapon in player.PlayerPawn.Value.WeaponServices.MyWeapons)
                                {
                                    if (weapon != null && weapon.IsValid && weapon.Value != null && weapon.Value.IsValid)
                                    {
                                        info.TransmitEntities.Remove(weapon.Index);
                                    }
                                }
                                break;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Weapon Invisibility] Transmit Error: {ex.Message}");
        }
    }


    private void ChangePlayerVisible(CCSPlayerController? player, int alpha)
    {
        try
        {
            if (player == null || !player.IsValid || player.PlayerPawn?.Value == null) 
                return;

            var playerPawn = player.PlayerPawn.Value;

            if (alpha == 0)
            {
                playerPawn.AcceptInput("DisableShadow");
                playerPawn.RenderMode = RenderMode_t.kRenderNone;
            }
            else
            {
                playerPawn.AcceptInput("EnableShadow");
                playerPawn.RenderMode = RenderMode_t.kRenderTransColor;
            }

            playerPawn.Render = Color.FromArgb(alpha, 255, 255, 255);
            Utilities.SetStateChanged(playerPawn, "CBaseModelEntity", "m_clrRender");
            Utilities.SetStateChanged(playerPawn, "CBaseModelEntity", "m_nRenderMode");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Weapon Invisibility] ChangePlayerVisible Error: {ex.Message}");
        }
    }

    private class PlayerData
    {
        public ulong SteamId { get; set; }
        public bool HideWeapons { get; set; }
    }
}