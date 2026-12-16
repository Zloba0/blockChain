using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text;


//Если вы нормальный программист, не смотрите, беригите глаза, я это спидранил.
//Остальные проекты тоже, но да ладно.
 

namespace BCC
{
    class Aux
    {
        private static String Blake(String data) { return Blake3.Hasher.Hash(Encoding.UTF8.GetBytes(data)).ToString(); }

        private static String SHA(String data)
        {
            if (string.IsNullOrEmpty(data))
                return string.Empty;

            using (var sha = SHA512.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(data);
                byte[] hashBytes = sha.ComputeHash(bytes);
                return BitConverter.ToString(hashBytes).Replace("-", string.Empty); 
            }
        }

        public static String Hash(String data) { return Aux.Blake(data); }

        public static event Action<string>? Logged;
        public static void Log(String log) { Logged?.Invoke(log); }
    }

    class Network : IDisposable
    {
        List<Node> nodes = new List<Node>();
        List<Data> pool = new List<Data>();   
        public IReadOnlyList<Node> Nodes => nodes.AsReadOnly();
        public int PendingCount => pool.Count;

        private readonly CancellationTokenSource lifetime = new();
        public CancellationToken Lifetime { get; }

        public Network() { Lifetime = lifetime.Token; }

        public void Dispose()
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }

        public int latency_ms = 100;      // базовая задержка доставки пакета
        public double loss_rate = 0.05;   // вероятность потери пакета (0..1)
        public int hb_interval_ms = 400;  // период пульса узла
        public int timeout_ms = 1500;     // молчание дольше этого — узел «умер»

        public async void Deliver(Action on_delivered)
        {
            if (Lifetime.IsCancellationRequested || Random.Shared.NextDouble() < loss_rate)
                return;

            try
            {
                await Task.Delay(Random.Shared.Next(latency_ms) + latency_ms / 2, Lifetime)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (Lifetime.IsCancellationRequested)
            {
                return;
            }

            if (!Lifetime.IsCancellationRequested)
                on_delivered();
        }

        // узел проявил активность — обновляем время, когда его последний раз видели
        public void Touch(Node n) { n.Touch(); }

        // живость вычисляется, а не хранится
        public bool IsAlive(Node n) { return n.LastSeenAgeMs() <= timeout_ms; }


        public void BroadcastChain(Node sender, Blockchain chain)
        {
            foreach (var n in nodes.Where(x => x != sender)) Deliver(() => n.ReceiveChain(sender, chain));
        }

        public void Synchronize()
        {
            Blockchain? best = null;

            foreach (var n in nodes)
            {
                bool alive = IsAlive(n);

                // детекция переходов жив <-> мёртв (раньше узел «умирал» мгновенно по флагу)
                if (alive && !n.ReportedAlive()) { Aux.Log("[net] node " + n.name + " is BACK"); n.MarkAlive(); }
                if (!alive && n.ReportedAlive()) { Aux.Log("[net] node " + n.name + " LOST (timeout)"); n.MarkDead(); }

                if (!alive) continue; // «умерший» в консенсусе не участвует
                Blockchain c = n.Get_blockchain();
                if (c.Check() && (best == null || c.Count() > best.Count()))
                    best = c;
            }

            if (best == null) return;

            foreach (var n in nodes)
                if (n.IsRunning() && IsAlive(n) && n.ChainLength() < best.Count())
                    Deliver(() => n.ReceiveChain(null, best));
        }

        public void Enter(String name, User user)
        {
            Blockchain ch;
            if (nodes.Count > 0) ch = nodes[0].Get_blockchain();
            else ch = new Blockchain(0);

            nodes.Add(new Node(name, user, ch, this));
            Aux.Log("Entered node: " + name);
        }

        public bool Transaction(String sender, String receiver, uint amount)
        {
            foreach (var n in nodes)
                if (n.GetUser() != null && n.GetUser().GetName() == sender)
                {
                    if (!n.GetUser().Withdraw(amount)) return false;
                    pool.Add(new Data(sender, receiver, amount, ""));
                    Aux.Log("Action queued: " + sender + " -> " + receiver + " " + amount);
                    return true;
                }
            return false;
        }

        public void Tick(byte difficulty = 0)
        {
            Synchronize();
            //Node? miner = nodes.FirstOrDefault(n => n.miner && n.IsRunning());
            //if (miner == null || pool.Count == 0) return;
            Node? miner = null;  //теперь ищется живой майнер
            foreach (var n in nodes)
                if (n.miner && n.IsRunning() && IsAlive(n) && (miner == null || n.ChainLength() > miner.ChainLength()))
                    miner = n;

            if (miner == null || pool.Count == 0) return; // живых майнеров нет — пул копится


            Data tx = pool[0];
            pool.RemoveAt(0);

            if (miner.AddBlock(tx, difficulty))
            {
                foreach (var n in nodes)
                    if (n.GetUser() != null && n.GetUser().GetName() == tx.GetReceiver())
                    { n.GetUser().Deposit(tx.GetAmount()); break; }

                miner.Give_salary(13u * difficulty);
                BroadcastChain(miner, miner.Get_blockchain());
            }
            else pool.Insert(0, tx);
        }

        Node? Find(String name) { return nodes.FirstOrDefault(n => n.name == name); }
        public void On_node(String name) { Find(name)?.On(); }
        public void Off_node(String name) { Find(name)?.Off(); }

        public void Set_miner(String name) { for (int i = 0; i < nodes.Count; i++) if (nodes[i].name == name) { nodes[i].miner = true; return; } }
        public void Unset_miner(String name) { for (int i = 0; i < nodes.Count; i++) if (nodes[i].name == name) { nodes[i].miner = false; return; } }

        public String List()
        {
            String output = "";
            for (int i = 0; i < nodes.Count; i++)
                output += nodes[i].List();
            output += "Pool: " + pool.Count + "\n";
            return output;
        }
    }

    class Node
    {
        public String name;
        public String Name => name;
        volatile bool running;
        public bool miner { get; set; }
        User user;
        Blockchain blockchain;
        Network net;


        DateTime last_seen;
        bool reported_alive;
        object chain_lock = new object();



        public Node(String name, User user, Blockchain blockchain, Network net)
        {
            this.name = name;
            this.user = user;
            this.blockchain = blockchain;
            this.net = net;

            last_seen = DateTime.UtcNow; // иначе новый узел мгновенно «умирает» до первого пульса
            reported_alive = true;
            running = true;

            _ = Heartbeat(); // запускаем пульс
            Aux.Log("Node " + name + " is ON now");

            //On();
        }

        //  пульс — пока узел работает, он регулярно подаёт голос через канал
        async Task Heartbeat()
        {
            try
            {
                while (!net.Lifetime.IsCancellationRequested)
                {
                    if (running) net.Deliver(() => net.Touch(this));
                    await Task.Delay(net.hb_interval_ms, net.Lifetime).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (net.Lifetime.IsCancellationRequested)
            {
            }
        }

        public void On()
        {
            running = true;
            Aux.Log("Node " + name + " is ON now");
            net.Synchronize(); 
        }

        public void Off()
        {
            running = false;
            Aux.Log("Node " + name + " is OFF now");
        }

        public void Touch() { lock (chain_lock) if (running) last_seen = DateTime.UtcNow; }
        public long LastSeenAgeMs() { lock (chain_lock) return (long)(DateTime.UtcNow - last_seen).TotalMilliseconds; }
        public bool ReportedAlive() { return reported_alive; }
        public void MarkAlive() { reported_alive = true; }
        public void MarkDead() { reported_alive = false; }
        public int ChainLength() { lock (chain_lock) return blockchain.Count(); }

        public bool ReceiveChain(Node? from, Blockchain input)
        {
            if (!running) { Aux.Log("[" + name + "] offline and ignoring"); return false; }
            Touch(); // NEW: входящий пакет — тоже признак жизни

            lock (chain_lock)
            {
                if (!running || input.Count() <= blockchain.Count() || !input.Check())
                    return false;

                blockchain = input.Get_clone();
            }

            Aux.Log("[" + name + "] adopted chain");
            return true;
        }

        public bool AddBlock(Data data, byte? difficulty = null)
        {
            int index;
            lock (chain_lock)
            {
                if (!running) return false;
                blockchain.AddBlock(data, difficulty);
                index = blockchain.Count() - 1;
            }

            Aux.Log("[" + name + "] mined block #" + index);
            return true;
        }

        public bool IsRunning() { return running; }
        public User GetUser() { return user; }

        public Blockchain Get_blockchain() { lock (chain_lock) return blockchain.Get_clone(); }

        public bool Give_salary(uint amount)
        {
            if (miner)
            {
                user.Deposit(amount);
                return true;
            }
            else return false;
        }

        public String List()
        {
            String output = "";
            output += "------" + name + "------" + "\n";
            output += "Status: " + running + "\n";
            output += "Miner: " + miner.ToString() + "\n";
            output += "User >> : " + user.List() + "\n";
            return output;
        }
    }

    class User
    {
        String name;
        uint count;

        public User(String name, uint count) { this.name = name; this.count = count; }

        public String GetName() { return name; }
        public uint Balance => count;

        public bool Withdraw(uint amount)
        {
            if (count < amount) return false;
            count -= amount;
            return true;
        }

        public bool Deposit(uint amount) { count += amount; return true; }

        public String List() { return name + " " + count.ToString(); }
    }

    struct Data
    {
        String sender;
        String receiver;
        uint amount;
        String desc;

        public Data(String sender, String receiver, uint amount, String desc)
        {
            this.sender = sender;
            this.receiver = receiver;
            this.amount = amount;
            this.desc = desc;
        }

        public override String ToString() { return sender + receiver + amount.ToString() + desc; } // FIX: был private-метод "toString", Block вызывал object.ToString()
        public String Description => desc;
        public String GetSender() { return sender; }
        public String GetReceiver() { return receiver; }
        public uint GetAmount() { return amount; }
    }

    class Block
    {
        int index;
        UInt64 time;
        Data data;
        String hash;
        String previous_hash;
        int mine_aux;

        public Block(int index, Data data, String previous_hash, UInt64 time)
        {
            this.index = index;
            this.data = data;
            this.previous_hash = previous_hash;
            this.time = time;

            hash = "";
            mine_aux = int.MinValue;
        }

        public String Calc_hash()
        {
            String alldata = index.ToString() + time.ToString() + data.ToString() + previous_hash + mine_aux.ToString();
            return Aux.Hash(alldata);
        }

        public void Mine(byte zeros)
        {
            String target = new String('0', zeros);
            do
            {
                mine_aux++;
                hash = Calc_hash();
            } while (!hash.StartsWith(target));
        }

        public int Index => index;
        public String Hash => hash;
        public String PreviousHash => previous_hash;
        public int Nonce => mine_aux;
        public Data Transaction => data;
        public int TransactionCount => index == 0 ? 0 : 1;

        public String Get_hash() { return hash; }
        public String Get_previous_hash() { return previous_hash; }
    }

    class Blockchain
    {
        List<Block> chain = new List<Block>();
        byte zeros;
        UInt64 time;

        public Blockchain(byte zeros) : this(zeros, true) { }
        private Blockchain(byte zeros, bool with_genesis)
        {
            this.zeros = zeros;
            time = 0;
            if (!with_genesis) return;

            chain.Add(new Block(chain.Count, new Data("", "", 0, "Genesis"), "0", time));
            chain[0].Mine(zeros);
            time = 1;
        }

        public void AddBlock(Data data, byte? difficulty = null)
        {
            Block input = new Block(chain.Count, data, chain[chain.Count - 1].Get_hash(), time);
            input.Mine(difficulty ?? zeros);
            chain.Add(input);
            time++;
        }

        public bool CheckBlock(int index)
        {
            if (index < 0 || index >= chain.Count)
                return false;

            Block block = chain[index];
            string previousHash = index == 0 ? "0" : chain[index - 1].Get_hash();
            return block.Index == index && block.Get_hash() == block.Calc_hash() &&
                block.Get_previous_hash() == previousHash;
        }

        public bool Check()
        {
            for (int i = 0; i < chain.Count; i++)
                if (!CheckBlock(i)) return false;

            return true;
        }

        public Blockchain Get_clone()
        {
            Blockchain output = new Blockchain(zeros, false);
            output.time = time;
            output.chain = new List<Block>(chain);
            return output;
        }

        public IReadOnlyList<Block> Blocks => chain.AsReadOnly();
        public int Count() { return chain.Count; }
    }

}
