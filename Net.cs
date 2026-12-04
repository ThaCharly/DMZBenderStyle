using Godot;

namespace Extraction;

/// Ayudas de red: llamar al servidor o a un peer funcione igual si quien llama
/// es el host (que es servidor y jugador a la vez y no puede mandarse RPC a sí mismo).
public static class Net
{
    public static void ToServer(Node n, StringName method, params Variant[] args)
    {
        if (n.Multiplayer.IsServer()) n.Call(method, args);
        else n.RpcId(1, method, args);
    }

    public static void ToPeer(Node n, long peer, StringName method, params Variant[] args)
    {
        if (peer == n.Multiplayer.GetUniqueId()) n.Call(method, args);
        else if (System.Array.IndexOf(n.Multiplayer.GetPeers(), (int)peer) >= 0) n.RpcId(peer, method, args);
    }

    /// Quién mandó el RPC que se está ejecutando (llamada local = uno mismo).
    public static long Sender(Node n)
    {
        long s = n.Multiplayer.GetRemoteSenderId();
        return s == 0 ? n.Multiplayer.GetUniqueId() : s;
    }

    public static double Now => Time.GetTicksMsec() / 1000.0;
}

/// Todo lo que recibe disparos (jugadores y bots).
public interface IDamageable
{
    /// attackerPeer = 0 si fue un bot o el ambiente.
    void TakeDamage(int amount, long attackerPeer, string attackerName);
}
