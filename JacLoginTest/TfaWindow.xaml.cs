using CommunityToolkit.Mvvm.ComponentModel;
using JacLoginTest.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace JacLoginTest
{
    /// <summary>
    /// TfaWindow.xaml 的交互逻辑
    /// </summary>
    [INotifyPropertyChanged]
    public partial class TfaWindow : Window
    {
        public TfaWindow()
        {
            InitializeComponent();
            this.DataContext = this;
        }

        public TfaWindow(JacFastLoginHelper helper)
        {
            InitializeComponent();
            this.DataContext = this;
            this.helper = helper;
        }

        JacFastLoginHelper helper;

        [ObservableProperty]
        private string verifyCode;

        [ObservableProperty]
        private bool useSms = true;

        [ObservableProperty]
        private bool useMail;

        [ObservableProperty]
        private bool useJwb;

        [ObservableProperty]
        private string btnSendText = "发送验证码";

        [ObservableProperty]
        private bool btnSendEnabled = true;

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            var method = "";
            if (UseSms)
                method = "sms";
            if (UseMail)
                method = "email";
            if (UseJwb)
                method = "app";

            helper.SendVerifyCode(method);
            BtnSendEnabled = false;
            Task.Run(async () =>
            {
                for (int i = 0; i < 60; i++)
                {
                    await Task.Delay(1000);
                    BtnSendText = $"验证码已发送 ({60 - i})";
                }
                BtnSendEnabled = true;
                BtnSendText = $"发送验证码";
            });
        }

        private void ButtonSubmit_Click(object sender, RoutedEventArgs e)
        {
            helper.SubmitVerifyCode(VerifyCode);
            this.Close();
        }
    }
}
