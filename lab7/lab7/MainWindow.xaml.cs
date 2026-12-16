using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BCC;

namespace lab7;

public partial class MainWindow : Window
{
    private readonly Network network = new();
    private readonly ObservableCollection<Node> nodes = new();
    private readonly ObservableCollection<string> userNames = new();
    private readonly ObservableCollection<string> logs = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = logs;
        Aux.Logged += Log;
        network.Enter("Fx1Node", new User("Fx1", 42));
        network.Enter("Fx2Node", new User("Fx2", 42));
        network.Enter("Fx3Node", new User("Fx3", 24));
        network.Enter("Fx4Node", new User("Fx4", 42));
        network.Set_miner("Fx2Node");
        foreach (Node node in network.Nodes)
        {
            nodes.Add(node);
            userNames.Add(node.GetUser().GetName());
        }

        NodePicker.ItemsSource = nodes;
        NodePicker.SelectedIndex = 0;
        SenderInput.ItemsSource = ReceiverInput.ItemsSource = userNames;

        timer.Tick += (_, _) =>
        {
            network.Tick((byte)MiningDifficulty.SelectedIndex);
            RefreshView();
        };
        timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            Aux.Logged -= Log;
            network.Dispose();
        };
    }

    private void RefreshView()
    {
        if (NodePicker.SelectedItem is not Node node)
            return;

        var chain = node.Get_blockchain();
        var current = ChainGrid.ItemsSource as IReadOnlyList<Block>;
        if (current == null || current.Count != chain.Count() ||
            current[^1].Hash != chain.Blocks[^1].Hash)
        {
            bool followTip = ChainGrid.SelectedIndex < 0 || ChainGrid.SelectedIndex == ChainGrid.Items.Count - 1;
            int index = ChainGrid.SelectedIndex;
            ChainGrid.ItemsSource = chain.Blocks;
            ChainGrid.SelectedIndex = followTip ? chain.Count() - 1 : Math.Min(index, chain.Count() - 1);
            ChainGrid.ScrollIntoView(ChainGrid.SelectedItem);
        }

        BlocksPanel.Header = $"Блокчейн · {node.Name}";
        string connection = network.IsAlive(node) ? "На связи" : "Тайм-аут";
        NodeStatus.Text = $"{(node.IsRunning() ? "Включён" : "Выключен")} · {connection} · " +
            $"{(node.miner ? "Майнер" : "Без майнинга")} · {node.GetUser().GetName()} · Баланс {node.GetUser().Balance} · В очереди {network.PendingCount}";
        ToggleNode.Content = node.IsRunning() ? "Выключить" : "Включить";
        ToggleMiner.Content = node.miner ? "Снять роль майнера" : "Назначить майнером";
    }

    private void NodePicker_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshView();

    private void AddNode_Click(object sender, RoutedEventArgs e)
    {
        string nodeName = NewNodeName.Text.Trim();
        string userName = NewUserName.Text.Trim();
        if (nodeName.Length == 0 || userName.Length == 0 || !uint.TryParse(NewUserBalance.Text, out uint balance))
        {
            Log("Укажите имя узла, пользователя и целый неотрицательный баланс.");
            return;
        }

        if (nodes.Any(node => string.Equals(node.Name, nodeName, StringComparison.OrdinalIgnoreCase)) ||
            userNames.Contains(userName, StringComparer.OrdinalIgnoreCase))
        {
            Log("Узел или пользователь с таким именем уже существует.");
            return;
        }

        network.Enter(nodeName, new User(userName, balance));
        Node added = network.Nodes[^1];
        nodes.Add(added);
        userNames.Add(userName);
        NodePicker.SelectedItem = added;
        NewNodeName.Clear();
        NewUserName.Clear();
        NewUserBalance.Text = "0";
    }

    private void ToggleNode_Click(object sender, RoutedEventArgs e)
    {
        if (NodePicker.SelectedItem is not Node node)
            return;
        if (node.IsRunning())
            network.Off_node(node.name);
        else
            network.On_node(node.name);
        RefreshView();
    }

    private void ToggleMiner_Click(object sender, RoutedEventArgs e)
    {
        if (NodePicker.SelectedItem is not Node node)
            return;
        if (node.miner)
            network.Unset_miner(node.name);
        else
            network.Set_miner(node.name);
        RefreshView();
    }

    private void AddTransaction_Click(object sender, RoutedEventArgs e)
    {
        if (SenderInput.SelectedItem is not string from || ReceiverInput.SelectedItem is not string to ||
            !uint.TryParse(AmountInput.Text, out uint amount) || amount == 0)
        {
            Log("Выберите отправителя, получателя и укажите целую положительную сумму.");
            return;
        }

        if (network.Transaction(from, to, amount))
            AmountInput.Clear();
        else
            Log("Транзакция отклонена. Проверьте баланс отправителя.");
        RefreshView();
    }

    private void CheckBlock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Block block } || NodePicker.SelectedItem is not Node node)
            return;

        bool valid = node.Get_blockchain().CheckBlock(block.Index);
        Log($"{node.Name} · блок №{block.Index}: {(valid ? "валиден" : "невалиден")}.");
    }

    private void ChainGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        TransactionTree.Items.Clear();
        if (ChainGrid.SelectedItem is not Block block)
            return;

        var root = new TreeViewItem
        {
            Header = block.Index == 0 ? "Genesis" : $"Блок №{block.Index}",
            IsExpanded = true
        };
        if (block.TransactionCount > 0)
        {
            Data transaction = block.Transaction;
            var item = new TreeViewItem
            {
                Header = $"{transaction.GetSender()} → {transaction.GetReceiver()} · {transaction.GetAmount()}"
            };
            item.Items.Add(new TreeViewItem { Header = $"Отправитель: {transaction.GetSender()}" });
            item.Items.Add(new TreeViewItem { Header = $"Получатель: {transaction.GetReceiver()}" });
            item.Items.Add(new TreeViewItem { Header = $"Сумма: {transaction.GetAmount()}" });
            root.Items.Add(item);
        }

        TransactionTree.Items.Add(root);
    }

    private void Log(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => Log(message));
            return;
        }

        string entry = $"{DateTime.Now:HH:mm:ss}   {message}";
        logs.Add(entry);
        LogList.ScrollIntoView(entry);
    }
}
