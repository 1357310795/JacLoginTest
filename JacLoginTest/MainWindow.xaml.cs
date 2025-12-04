using CommunityToolkit.Mvvm.ComponentModel;
using JacLoginTest.Helpers;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using ZXing;
using ZXing.Windows.Compatibility;

namespace JacLoginTest
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    [INotifyPropertyChanged]
    public partial class MainWindow : Window
    {
        [ObservableProperty]
        private int loginType;

        [ObservableProperty]
        private string url = "https://my.sjtu.edu.cn/";

        [ObservableProperty]
        private string clientId = "KfiGI09p9N4cPSHn5V7p";

        [ObservableProperty]
        private string clientSecret = "64626D9129612AB319752F3298AD94FD97E9B9F7F8F7EAB9";

        [ObservableProperty]
        private string redirectUri = "https://net.sjtu.edu.cn";

        [ObservableProperty]
        private string scope = "";

        [ObservableProperty]
        private ImageSource imgSrc;

        [ObservableProperty]
        private string tip;

        [ObservableProperty]
        private string qrContent;

        [ObservableProperty]
        private double qrOpacity = 0.2;

        [ObservableProperty]
        private string logs = "欢迎来到 jAccount 登录测试！";

        JacFastLoginHelper helper;
        CookieContainer cc = new CookieContainer();

        public MainWindow()
        {
            InitializeComponent();
            this.DataContext = this;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            QrContent = "http://example.com";
        }

        partial void OnQrContentChanged(string value)
        {
            try
            {
                var writer = new BarcodeWriter()
                {
                    Format = BarcodeFormat.QR_CODE,
                    Options = new ZXing.Common.EncodingOptions()
                    {
                        Width = 200,
                        Height = 200
                    }
                };
                var bitmap = writer.Write(value);
                ImgSrc = BitmapHelper.ToBitmapSource(bitmap);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            if (helper != null)
            {
                RemoveHandlers();
                helper.Dispose();
            }
            if (LoginType == 0)
            {
                helper = new JacFastLoginHelper(new Uri(Url), cc);
            }
            else
            {
                helper = new JacFastLoginHelper(
                    ClientId,
                    ClientSecret,
                    new Uri(RedirectUri),
                    Scope,
                    cc
                );
            }
            AddHandlers();
            helper.Start();
        }

        private void AddHandlers()
        {
            helper.Prepared += Helper_Prepared;
            helper.QrCodeUpdated += Helper_QrCodeUpdated;
            helper.LoginFail += Helper_LoginFail;
            helper.ScanCompleted += Helper_ScanCompleted;
            helper.LoginSuccess += Helper_LoginSuccess;
            helper.TfaCodeSent += Helper_TfaCodeSent;
            helper.TfaNeeded += Helper_TfaNeeded;
            helper.OAuthLoginSuccess += Helper_OAuthLoginSuccess;
        }

        private void RemoveHandlers()
        {
            helper.Prepared -= Helper_Prepared;
            helper.QrCodeUpdated -= Helper_QrCodeUpdated;
            helper.LoginFail -= Helper_LoginFail;
            helper.ScanCompleted -= Helper_ScanCompleted;
            helper.LoginSuccess -= Helper_LoginSuccess;
            helper.TfaCodeSent -= Helper_TfaCodeSent;
            helper.TfaNeeded -= Helper_TfaNeeded;
            helper.OAuthLoginSuccess -= Helper_OAuthLoginSuccess;
        }

        private void Helper_TfaNeeded()
        {
            AddLog($"事件：Helper_TfaNeeded");
            Tip = "请进行二次认证";
            this.Dispatcher.Invoke(() =>
            {
                TfaWindow tfaWindow = new TfaWindow(helper);
                tfaWindow.Show();
            });
        }

        private void Helper_TfaCodeSent(string message)
        {
            AddLog($"事件：Helper_TfaCodeSent");
            AddLog(message);
            Tip = "请查收验证码";
        }

        private void Helper_LoginSuccess(Uri callbackUri)
        {
            AddLog($"事件：Helper_LoginSuccess");
            AddLog(callbackUri.OriginalString);
            QrContent = "http://example.com";
            QrOpacity = 0.2;
            Tip = "登录成功！";

            var cookie = cc.GetCookies(new Uri("https://jaccount.sjtu.edu.cn/"))
                .FirstOrDefault(x=>x.Name == "JAAuthCookie");
            if (cookie != null)
            {
                AddLog($"已获取到 JAAuthCookie");
                AddLog(cookie.Value);
            }
            else
            {
                AddLog($"找不到 JAAuthCookie！");
            }
        }

        private void Helper_ScanCompleted()
        {
            AddLog($"事件：Helper_ScanCompleted");
            Tip = "扫码成功";
            QrOpacity = 0.2;
        }

        private void Helper_LoginFail(string message)
        {
            AddLog($"事件：Helper_LoginFail");
            AddLog(message);
            QrContent = "http://example.com";
            QrOpacity = 0.2;
            Tip = "登录失败！";
        }

        private void Helper_QrCodeUpdated(string content)
        {
            AddLog($"事件：Helper_QrCodeUpdated");
            AddLog(content);
            QrContent = content;
            QrOpacity = 1;
            Tip = "";
        }

        private void Helper_Prepared()
        {
            AddLog($"事件：Helper_Prepared");
            Tip = "请稍后……";
        }

        private void Helper_OAuthLoginSuccess(JacFastLoginHelper.JacAppToken token)
        {
            AddLog($"事件：Helper_OAuthLoginSuccess");
            AddLog("获取到 AccessToken");
            AddLog(token.AccessToken);
            QrContent = "http://example.com";
            QrOpacity = 0.2;
            Tip = "登录成功！";
        }

        private void AddLog(string message)
        {
            Logs = Logs + "\n" + $"[{DateTime.Now.ToString("G")}] " + message;
            this.Dispatcher.Invoke(() =>
            {
                logBox.ScrollToEnd();
            });
        }
    }
}