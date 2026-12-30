using Microsoft.UI.Xaml.Controls;

namespace FrontDesk.Views.Dialogs;

public sealed partial class ReceiptPreviewDialog : ContentDialog
{
    public string ReceiptText { get; }

    public ReceiptPreviewDialog(string title, string receiptText)
    {
        Title = title;
        ReceiptText = receiptText;
        InitializeComponent();
    }
}

