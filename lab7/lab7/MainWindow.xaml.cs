using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Blockchain;

namespace lab7;

public partial class MainWindow : Window
{
    private readonly Blockchain.Blockchain blockchain = new(2);
    private readonly ObservableCollection<string> logs = new();

    public MainWindow()
    {
        InitializeComponent();
        ChainGrid.ItemsSource = blockchain.Blocks;
        LogList.ItemsSource = logs;
        SelectBlock(blockchain.Blocks[0]);
        Log("Создан блок Genesis.");
    }

    private void AddBlock_Click(object sender, RoutedEventArgs e)
    {
        Block block = blockchain.AddBlock();
        SelectBlock(block);
        Log($"Создан блок №{block.Index}.");
    }

    private void AddTransaction_Click(object sender, RoutedEventArgs e)
    {
        string from = SenderInput.Text.Trim();
        string to = ReceiverInput.Text.Trim();
        if (from.Length == 0 || to.Length == 0 || !uint.TryParse(AmountInput.Text, out uint amount) || amount == 0)
        {
            Log("Укажите отправителя, получателя и целую положительную сумму.");
            return;
        }

        Block block = blockchain.AddTransaction(new Data(from, to, amount, DescriptionInput.Text.Trim()));
        SelectBlock(block);
        Log($"Блок №{block.Index}: добавлена транзакция, хэш пересчитан. Проверка цепочки · {(blockchain.Check() ? "пройдена" : "ошибка")}.");
        SenderInput.Clear();
        ReceiverInput.Clear();
        AmountInput.Clear();
        DescriptionInput.Clear();
    }

    private void SelectBlock(Block block)
    {
        ChainGrid.SelectedItem = block;
        ChainGrid.ScrollIntoView(block);
    }

    private void ChainGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        TransactionTree.Items.Clear();
        if (ChainGrid.SelectedItem is not Block block)
            return;

        string title = block.Index == 0 ? "Genesis" : $"Блок №{block.Index}";
        var root = new TreeViewItem { Header = $"{title} · транзакций: {block.Transactions.Count}", IsExpanded = true };
        foreach (Data transaction in block.Transactions)
        {
            var item = new TreeViewItem { Header = $"{transaction.Sender} → {transaction.Receiver} · {transaction.Amount}" };
            item.Items.Add(new TreeViewItem { Header = $"Отправитель: {transaction.Sender}" });
            item.Items.Add(new TreeViewItem { Header = $"Получатель: {transaction.Receiver}" });
            item.Items.Add(new TreeViewItem { Header = $"Сумма: {transaction.Amount}" });
            if (transaction.Description.Length > 0)
                item.Items.Add(new TreeViewItem { Header = $"Описание: {transaction.Description}" });

            root.Items.Add(item);
        }

        TransactionTree.Items.Add(root);
    }

    private void Log(string message)
    {
        string entry = $"{DateTime.Now:HH:mm:ss}   {message}";
        logs.Add(entry);
        LogList.ScrollIntoView(entry);
    }
}
