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
        private static String Blake(String data) { return ""; }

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

        public static String Hash(String data) { return Aux.SHA(data); }

        public static void Log(String log) { Console.WriteLine(log); }
    }

    class Network
    {
        List<Node> nodes = new List<Node>();
        List<Data> pool = new List<Data>();   
        bool mining_on;

        public void BroadcastChain(Node sender, Blockchain chain)
        {
            foreach (var n in nodes.Where(x => x != sender)) n.ReceiveChain(sender, chain);
        }

        public void Synchronize()
        {
            Blockchain best = null;

            foreach (var n in nodes)
            {
                if (!n.IsRunning()) continue;  //В мыслях есть добавить задержку: если узел не отвечает через определеннное время -> он не работает
                Blockchain c = n.Get_blockchain();
                if (c.Check() && (best == null || c.Count() > best.Count()))
                    best = c;
            }

            if (best == null) return;

            foreach (var n in nodes)
                n.ReceiveChain(null, best);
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

        public void Start(byte zeros, int tick_ms)
        {
            mining_on = true;
            Task.Run(() =>
            {
                while (mining_on)
                {
                    Task.Delay(tick_ms).Wait();
                    Synchronize();

                    Node miner = nodes.FirstOrDefault(n => n.miner && n.IsRunning());
                    if (miner == null || pool.Count == 0) continue; 

                    Data tx = pool[0];
                    pool.RemoveAt(0);

                    if (miner.AddBlock(tx))
                    {
                        foreach (var n in nodes) 
                            if (n.GetUser() != null && n.GetUser().GetName() == tx.GetReceiver())
                            { n.GetUser().Deposit(tx.GetAmount()); break; }

                        miner.Give_salary(13);

                        BroadcastChain(miner, miner.Get_blockchain());
                    }
                    else pool.Insert(0, tx); 
                }
            });
        }

        Node Find(String name) { return nodes.FirstOrDefault(n => n.name == name); }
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
        bool running;
        public bool miner { get; set; }
        User user;
        Blockchain blockchain;
        Network net;

        public Node(String name, User user, Blockchain blockchain, Network net)
        {
            this.name = name;
            this.user = user;
            this.blockchain = blockchain;
            this.net = net;

            On();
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

        public bool ReceiveChain(Node from, Blockchain input)
        {
            if (!running) { Aux.Log("[" + name + "] offline and ignoring"); return false; }
            if (input != null && input.Count() > blockchain.Count() && input.Check())
            {
                blockchain = input.Get_clone();
                Aux.Log("[" + name + "] adopted chain");
                return true;
            }
            return false;
        }

        public bool AddBlock(Data data)
        {
            if (!running) return false;
            blockchain.AddBlock(data);
            Aux.Log("[" + name + "] mined block #" + (blockchain.Count() - 1));
            return true;
        }

        public bool IsRunning() { return running; }
        public User GetUser() { return user; }

        public Blockchain Get_blockchain() { return blockchain.Get_clone(); }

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

            chain.Add(new Block(chain.Count, new Data(null, null, 0, "Genesis"), "0", time));
            chain[0].Mine(zeros);
            time = 1;
        }

        public void AddBlock(Data data)
        {
            Block input = new Block(chain.Count, data, chain[chain.Count - 1].Get_hash(), time);
            input.Mine(zeros);
            chain.Add(input);
            time++;
        }

        public bool Check()
        {
            if (chain.Count > 1)
                for (int i = 1; i < chain.Count; i++)
                {
                    if (chain[i].Get_hash() != chain[i].Calc_hash()) return false;
                    if (chain[i].Get_previous_hash() != chain[i - 1].Get_hash()) return false;
                }
            return true;
        }

        public Blockchain Get_clone()
        {
            Blockchain output = new Blockchain(zeros, false);
            output.time = time;
            output.chain = new List<Block>(chain);
            return output;
        }

        public int Count() { return chain.Count; }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            var hub = new Network();
            hub.Enter("Fx1Node", new User("Fx1", 42));
            hub.Enter("Fx2Node", new User("Fx2", 42));
            hub.Enter("Fx3Node", new User("Fx3", 24));
            hub.Enter("Fx4Node", new User("Fx4", 42));

            Aux.Log(hub.List());

            hub.Set_miner("Fx2Node");
            hub.Start(0, 1000); 

            hub.Transaction("Fx1", "Fx2", 10);
            hub.Transaction("Fx2", "Fx3", 5);

            Console.ReadKey();
            hub.Off_node("Fx2Node");   
            hub.Set_miner("Fx1Node");  
            hub.Transaction("Fx3", "Fx1", 7);

            Console.ReadKey();
            hub.On_node("Fx2Node");    

            Aux.Log(hub.List());

            Console.ReadLine();
        }
    }
}






