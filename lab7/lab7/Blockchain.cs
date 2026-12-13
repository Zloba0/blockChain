using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using Blake3;

namespace Blockchain;

internal static class Aux
{
    public static string Blake(string data) => Hasher.Hash(Encoding.UTF8.GetBytes(data)).ToString();
}

internal class User
{
    public string Name { get; }
    public uint Count { get; private set; }

    public User(string name, uint count)
    {
        Name = name;
        Count = count;
    }

    public bool Withdraw(uint amount)
    {
        if (amount > Count)
            return false;

        Count -= amount;
        return true;
    }

    public bool Deposit(uint amount)
    {
        if (amount > uint.MaxValue - Count)
            return false;

        Count += amount;
        return true;
    }
}

internal readonly record struct Data(string Sender, string Receiver, uint Amount, string Description);

internal class Block
{
    public int Index { get; }
    public ulong Time { get; }
    public IReadOnlyList<Data> Transactions { get; }
    public string Hash { get; private set; } = "";
    public string PreviousHash { get; }
    public long Nonce { get; private set; }

    public Block(int index, IEnumerable<Data> transactions, string previousHash, ulong time)
    {
        Index = index;
        Transactions = Array.AsReadOnly(transactions.ToArray());
        PreviousHash = previousHash;
        Time = time;
    }

    public string Calc_hash()
    {
        string payload = JsonSerializer.Serialize(new { Index, Time, Transactions, PreviousHash, Nonce });
        return Aux.Blake(payload);
    }

    public void Mine(byte zeros)
    {
        string target = new('0', zeros);
        Nonce = 0;
        while (true)
        {
            Hash = Calc_hash();
            if (Hash.StartsWith(target, StringComparison.Ordinal))
                return;

            Nonce++;
        }
    }

    public string Get_hash() => Hash;
    public string Get_previous_hash() => PreviousHash;
}

internal class Blockchain
{
    private readonly ObservableCollection<Block> chain = new();
    private readonly string target;
    private readonly byte zeros;
    private ulong time;

    public ReadOnlyObservableCollection<Block> Blocks { get; }

    public Blockchain(byte zeros)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(zeros, (byte)64);
        this.zeros = zeros;
        target = new string('0', zeros);
        Blocks = new ReadOnlyObservableCollection<Block>(chain);
        AddBlock();
    }

    public Block AddBlock()
    {
        string previousHash = chain.Count == 0 ? "0" : chain[^1].Get_hash();
        var input = new Block(chain.Count, Array.Empty<Data>(), previousHash, time);
        input.Mine(zeros);
        chain.Add(input);
        time++;
        return input;
    }

    public Block AddTransaction(Data transaction)
    {
        if (chain.Count == 1)
            AddBlock();

        Block last = chain[^1];
        var updated = new Block(last.Index, last.Transactions.Append(transaction),
            last.PreviousHash, last.Time);
        updated.Mine(zeros);
        chain[^1] = updated;
        return updated;
    }

    public bool Check()
    {
        string previousHash = "0";
        for (int i = 0; i < chain.Count; i++)
        {
            Block block = chain[i];
            if (block.Index != i || block.Get_previous_hash() != previousHash ||
                !block.Get_hash().StartsWith(target, StringComparison.Ordinal) ||
                block.Get_hash() != block.Calc_hash())
                return false;

            previousHash = block.Get_hash();
        }

        return true;
    }
}
