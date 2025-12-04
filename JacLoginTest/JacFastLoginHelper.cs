using Newtonsoft.Json;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.RegularExpressions;
using System.Web;
using Teru.Code.Models;
using Teru.Code.Services;

namespace JacLoginTest.Helpers
{
    public class JacFastLoginHelper
    {
        #region Enums
        public enum StateEnum
        {
            None,
            Init,
            InitSocket,
            WaitForScan,
            ScanComplete,
            NeedSms,
            SendSms,
            WaitForSmsCode,
            CheckSmsCode,
            RedirectBack,
            Done,
            Error,
        }
        public enum LoginTypeEnum
        {
            OAuth,
            Simple,
        }
        #endregion

        #region Private 
        private CookieContainer cookieContainer;
        private Uri targetUri;
        private Uri jaloginUrl;
        private string uuid;
        private string verifyCode;
        private string tfaMethod;
        private string clientId;
        private string clientSecret;
        private string account;
        private Uri redirectUri;
        private string scope;
        private Uri callbackUri;
        private ClientWebSocket ws;
        private CancellationTokenSource cts = new CancellationTokenSource();
        private LoopWorker worker = new LoopWorker();
        private HttpClient client;
        private StateEnum state;
        private LoginTypeEnum loginType;
        private JacAppToken token;
        #endregion

        #region Public

        public delegate void LoginSuccessDelegate(Uri callbackUri);
        public delegate void OAuthLoginSuccessDelegate(JacAppToken token);
        public delegate void LoginFailDelegate(string message);
        public delegate void PreparedDelegate();
        public delegate void QrCodeUpdatedDelegate(string content);
        public delegate void ScanCompletedDelegate();
        public delegate void TfaNeededDelegate();
        public delegate void TfaCodeSentDelegate(string message);

        public event LoginSuccessDelegate LoginSuccess;
        public event OAuthLoginSuccessDelegate OAuthLoginSuccess;
        public event LoginFailDelegate LoginFail;
        public event PreparedDelegate Prepared;
        public event QrCodeUpdatedDelegate QrCodeUpdated;
        public event ScanCompletedDelegate ScanCompleted;
        public event TfaNeededDelegate TfaNeeded;
        public event TfaCodeSentDelegate TfaCodeSent;
        #endregion

        #region Constructor
        public JacFastLoginHelper(Uri targetUri, CookieContainer cc = null)
        {
            this.cookieContainer = cc ?? new CookieContainer();
            this.targetUri = targetUri;
            this.client = new HttpClient(new HttpClientHandler() { AllowAutoRedirect = true, CookieContainer = cookieContainer, UseCookies = true });
            this.state = StateEnum.None;
            this.loginType = LoginTypeEnum.Simple;
        }

        public JacFastLoginHelper(string clientId, string clientSecret, Uri redirectUri, string scope, CookieContainer cc = null)
        {
            this.cookieContainer = cc ?? new CookieContainer();
            this.clientId = clientId;
            this.clientSecret = clientSecret;
            this.redirectUri = redirectUri;
            this.scope = scope;
            this.client = new HttpClient(new HttpClientHandler() { AllowAutoRedirect = true, CookieContainer = cookieContainer, UseCookies = true });
            this.state = StateEnum.None;
            this.loginType = LoginTypeEnum.OAuth;
        }
        #endregion

        #region Public
        public StateEnum State => state;
        public void SendVerifyCode(string method)
        {
            tfaMethod = method;
            state = StateEnum.SendSms;
        }

        public void SubmitVerifyCode(string code)
        {
            verifyCode = code;
            state = StateEnum.CheckSmsCode;
        }
        #endregion

        #region Liftime
        public void Start()
        {
            MainLoop();
        }

        public void Refresh()
        {
            Dispose();
            Start();
        }

        private void Fail(string message)
        {
            if (state == StateEnum.None || state == StateEnum.Error)
                return;
            state = StateEnum.Error;
            LoginFail?.Invoke(message);
            Dispose();
        }

        public void Dispose()
        {
            state = StateEnum.None;
            try
            {
                cts.Cancel();
                worker.StopRun();
                ws?.CloseAsync(WebSocketCloseStatus.Empty, "", CancellationToken.None);
            }
            catch (Exception ex)
            {

            }
            finally
            {
                cts = new CancellationTokenSource();
            }
        }
        #endregion

        #region Main
        private void MainLoop()
        {
            Task.Run(async () => {
                bool loop = true;
                CancellationToken ct = cts.Token;
                while (loop && !ct.IsCancellationRequested)
                {
                    switch (state)
                    {
                        case StateEnum.None:
                            worker = new LoopWorker();
                            worker.Interval = 50 * 1000;
                            worker.CanRun += () => true;
                            worker.Go += Worker_Go;
                            ws = new ClientWebSocket();
                            state = StateEnum.Init;
                            if (loginType == LoginTypeEnum.Simple)
                                jaloginUrl = targetUri;
                            else
                                jaloginUrl = new Uri($"https://jaccount.sjtu.edu.cn/oauth2/authorize?client_id={clientId}&response_type=code&redirect_uri={HttpUtility.UrlEncode(redirectUri.OriginalString)}&scope={scope}");
                            break;
                        case StateEnum.Init:
                            CommonResult<string> res1 = await DoRequestJaLogin(ct);
                            if (!res1.Success)
                            {
                                Fail(res1.Message);
                                loop = false;
                                break;
                            }
                            if (res1.Success && res1.Message == "authorized")
                            {
                                state = StateEnum.RedirectBack;
                                break;
                            }
                            if (res1.Success && res1.Message == "sms")
                            {
                                TfaNeeded?.Invoke();
                                state = StateEnum.NeedSms;
                                break;
                            }
                            state = StateEnum.InitSocket;
                            break;
                        case StateEnum.InitSocket:
                            CommonResult res2 = await DoInitWebSocket(ct);
                            if (!res2.success)
                            {
                                Fail(res2.result);
                                loop = false;
                                break;
                            }
                            worker.StartRun();
                            state = StateEnum.WaitForScan;
                            loop = true;
                            break;
                        case StateEnum.WaitForScan:
                            break;
                        case StateEnum.ScanComplete:
                            ScanCompleted?.Invoke();
                            jaloginUrl = new Uri("https://jaccount.sjtu.edu.cn/jaccount/expresslogin?uuid=" + uuid);
                            state = StateEnum.Init;
                            break;
                        case StateEnum.NeedSms:
                            loop = true;
                            break;
                        case StateEnum.SendSms:
                            CommonResult<string> res3 = await DoSendVerifyCode(tfaMethod, ct);
                            if (!res3.Success)
                            {
                                Fail(res3.Message);
                                loop = false;
                                break;
                            }
                            TfaCodeSent?.Invoke(res3.Result);
                            state = StateEnum.WaitForSmsCode;
                            loop = true;
                            break;
                        case StateEnum.WaitForSmsCode:
                            break;
                        case StateEnum.CheckSmsCode:
                            CommonResult res4 = await DoCheckVerifyCode(verifyCode, ct);
                            if (!res4.success)
                            {
                                Fail(res4.result);
                                loop = false;
                                break;
                            }
                            state = StateEnum.Init;
                            break;
                        case StateEnum.RedirectBack:
                            if (loginType == LoginTypeEnum.Simple)
                            {
                                LoginSuccess?.Invoke(callbackUri);
                                Dispose();
                                loop = false;
                                break;
                            }
                            CommonResult res5 = await DoGetToken(callbackUri, ct);
                            if (!res5.success)
                            {
                                Fail(res5.result);
                                loop = false;
                                break;
                            }
                            state = StateEnum.Done;
                            break;
                        case StateEnum.Done:
                            OAuthLoginSuccess?.Invoke(token);
                            Dispose();
                            loop = false;
                            break;
                        case StateEnum.Error:
                            loop = false;
                            break;
                    }
                }
                await Task.Delay(20);
            });
        }

        private async Task<CommonResult<string>> DoRequestJaLogin(CancellationToken ct)
        {
            try
            {
                var resp = await client.GetAsync(jaloginUrl, ct);

                while (resp.StatusCode == HttpStatusCode.Found && resp.Headers.Location.Scheme == "http")
                {
                    resp = await client.GetAsync(resp.Headers.Location, ct);
                }

                if (!resp.IsSuccessStatusCode)
                {
                    return new CommonResult<string>(false, $"服务器响应 {resp.StatusCode}");
                }
                var targetHost = loginType == LoginTypeEnum.OAuth ? redirectUri.Host : targetUri.Host;
                if (resp.RequestMessage.RequestUri.Host == targetHost)
                {
                    callbackUri = resp.RequestMessage.RequestUri;
                    return new CommonResult<string>(true, "authorized");
                }

                var sr = new StreamReader(await resp.Content.ReadAsStreamAsync());
                var html = await sr.ReadToEndAsync();

                if (html == null || html == "")
                    return new CommonResult<string>(false, $"空内容");

                if (html.Contains("2fa/loginVerify"))
                {
                    var reg1 = new Regex(@"account: '(.+?)',");
                    var match1 = reg1.Match(html);
                    if (!match1.Success)
                    {
                        return new CommonResult<string>(false, "匹配失败，找不到account");
                    }
                    account = match1.Groups[1].Value;
                    jaloginUrl = resp.RequestMessage.RequestUri;
                    return new CommonResult<string>(true, "sms");
                }

                var reg2 = new Regex(@"uuid: ""(.+?)""");
                var match = reg2.Match(html);
                if (!match.Success)
                    return new CommonResult<string>(false, $"未找到uuid");

                Prepared?.Invoke();
                uuid = match.Groups[1].Value;
                return new CommonResult<string>(true, "", uuid);
            }
            catch (Exception ex)
            {
                return new CommonResult<string>(false, $"发生异常：{ex.Message}");
            }
        }

        private async Task<CommonResult> DoInitWebSocket(CancellationToken ct)
        {
            try
            {
                await ws.ConnectAsync(new Uri($"wss://jaccount.sjtu.edu.cn/jaccount/sub/{uuid}"), ct);

#pragma warning disable CS4014 // 由于此调用不会等待，因此在调用完成前将继续执行当前方法
#pragma warning disable CS8604 // 引用类型参数可能为 null。
                Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        MemoryStream ms = new MemoryStream();
                        var messageBuffer = WebSocket.CreateClientBuffer(8192, 8192);
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await ws.ReceiveAsync(messageBuffer, ct);
                            ms.Write(messageBuffer.Array, messageBuffer.Offset, result.Count);

                        }
                        while (!result.EndOfMessage);
                        if (ms.Length != 0)
                        {
                            Task.Run(() => { MessageReceived(ms); });
                        }
                    }
                });
#pragma warning restore CS8604 // 引用类型参数可能为 null。
#pragma warning restore CS4014 // 由于此调用不会等待，因此在调用完成前将继续执行当前方法

                return new CommonResult(ws.State == WebSocketState.Open ? true : false, "");
            }
            catch (Exception ex)
            {
                return new CommonResult(false, $"发生异常：{ex.Message}");
            }
        }

        private async Task<CommonResult> DoSendGetPayload(CancellationToken ct)
        {
            try
            {
                string message = "{ \"type\": \"UPDATE_QR_CODE\" }";
                ArraySegment<byte> bytes = new ArraySegment<byte>(System.Text.Encoding.ASCII.GetBytes(message));
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);

                return new CommonResult(true, "");
            }
            catch (Exception ex)
            {
                return new CommonResult(false, $"发生异常：{ex.Message}");
            }
        }

        private async Task<CommonResult<string>> DoSendVerifyCode(string method, CancellationToken ct)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Post, "https://jaccount.sjtu.edu.cn/jaccount/2fa/loginVerify");
                var form = new Dictionary<string, string>();
                form.Add("c", method);
                req.Content = new FormUrlEncodedContent(form);
                req.Headers.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9");
                var resp = await client.SendAsync(req);
                resp.EnsureSuccessStatusCode();

                var body = await resp.Content.ReadAsStringAsync();
                var json = JsonConvert.DeserializeObject<JacLoginResWrapper<JacLoginSmsSend>>(body);
                if (json.Errno != 0)
                {
                    return new CommonResult<string>(false, json.Error);
                }

                return new CommonResult<string>(true, "", json.Entities.First().Msg);
            }
            catch (Exception ex)
            {
                return new CommonResult<string>(false, $"发生异常：{ex.Message}");
            }
        }

        private async Task<CommonResult> DoCheckVerifyCode(string code, CancellationToken ct)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Post, "https://jaccount.sjtu.edu.cn/jaccount/2faVerify");
                var form = new Dictionary<string, string>();
                form.Add("account", account);
                form.Add("captcha", code);
                form.Add("trust", "true");
                req.Content = new FormUrlEncodedContent(form);
                req.Headers.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9");
                var resp = await client.SendAsync(req);
                resp.EnsureSuccessStatusCode();

                var body = await resp.Content.ReadAsStringAsync();
                var json = JsonConvert.DeserializeObject<JacLoginSmsVerify>(body);
                if (!json.Success)
                {
                    return new CommonResult(false, json.Error);
                }

                return new CommonResult(true, "");
            }
            catch (Exception ex)
            {
                return new CommonResult(false, $"发生异常：{ex.Message}");
            }
        }

        private async Task<CommonResult> DoGetToken(Uri callback_uri, CancellationToken ct)
        {
            try
            {
                var param_dict = HttpUtility.ParseQueryString(callback_uri.Query);
                var values = param_dict.GetValues("code");
                if (values.Length == 0)
                    return new CommonResult(false, "找不到 code");

                var req = new HttpRequestMessage(HttpMethod.Post, "https://jaccount.sjtu.edu.cn/oauth2/token");
                var form = new Dictionary<string, string>();
                form.Add("code", values.First());
                form.Add("grant_type", "authorization_code");
                form.Add("client_secret", clientSecret);
                form.Add("client_id", clientId);
                form.Add("redirect_uri", redirectUri.OriginalString);
                req.Content = new FormUrlEncodedContent(form);
                req.Headers.Accept.ParseAdd("application/json");
                var resp = await client.SendAsync(req);
                resp.EnsureSuccessStatusCode();

                var body = await resp.Content.ReadAsStringAsync();
                token = JsonConvert.DeserializeObject<JacAppToken>(body);
                if (token.Error != null)
                {
                    return new CommonResult(false, token.ErrorDescription);
                }

                return new CommonResult(true, "");
            }
            catch (Exception ex)
            {
                return new CommonResult(false, $"发生异常：{ex.Message}");
            }

        }

        private void MessageReceived(MemoryStream ms)
        {
            try
            {
                ms.Position = 0;
                StreamReader sr = new StreamReader(ms);
                var message = sr.ReadToEnd();
                var dto = JsonConvert.DeserializeObject<LoginPayloadDto>(message);
                if (dto.Error != 0)
                    throw new Exception($"{dto.Error}");
                switch (dto.Type.ToUpper())
                {
                    case "UPDATE_QR_CODE":
                        var ts = dto.Payload.Ts;
                        var sig = dto.Payload.Sig;
                        QrCodeUpdated?.Invoke($"https://jaccount.sjtu.edu.cn/jaccount/confirmscancode?uuid={uuid}&ts={ts}&sig={sig}");
                        break;
                    case "LOGIN":
                        state = StateEnum.ScanComplete;
                        break;
                }
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
            }
        }

        private TaskState Worker_Go(CancellationTokenSource cts)
        {
            try
            {
                var res = DoSendGetPayload(cts.Token).GetAwaiter().GetResult();
                if (!res.success)
                {
                    Fail(res.result);
                    return TaskState.Error;
                }
                else
                    return TaskState.Started;
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
                return TaskState.Error;
            }
        }
        #endregion

        #region classes
        public partial class JacLoginResWrapper<T>
        {
            [JsonProperty("entities")]
            public List<T> Entities { get; set; }

            [JsonProperty("errno")]
            public long Errno { get; set; }

            [JsonProperty("error")]
            public string Error { get; set; }

            [JsonProperty("total")]
            public long Total { get; set; }
        }

        public partial class JacLoginSmsSend
        {
            [JsonProperty("code", NullValueHandling = NullValueHandling.Ignore)]
            public string Code { get; set; }

            [JsonProperty("msg", NullValueHandling = NullValueHandling.Ignore)]
            public string Msg { get; set; }

            [JsonProperty("retrySeconds", NullValueHandling = NullValueHandling.Ignore)]
            public long? RetrySeconds { get; set; }

            [JsonProperty("success", NullValueHandling = NullValueHandling.Ignore)]
            public bool? Success { get; set; }
        }

        public partial class JacLoginSmsVerify
        {
            [JsonProperty("entities")]
            public object Entities { get; set; }

            [JsonProperty("errno")]
            public long Errno { get; set; }

            [JsonProperty("error")]
            public string Error { get; set; }

            [JsonProperty("nextToken")]
            public object NextToken { get; set; }

            [JsonProperty("success")]
            public bool Success { get; set; }

            [JsonProperty("total")]
            public long Total { get; set; }

            [JsonProperty("type")]
            public object Type { get; set; }
        }

        public partial class JacAppToken
        {
            [JsonProperty("access_token")]
            public string AccessToken { get; set; }

            [JsonProperty("expires_in")]
            public long ExpiresIn { get; set; }

            [JsonProperty("id_token")]
            public string IdToken { get; set; }

            [JsonProperty("refresh_token")]
            public string RefreshToken { get; set; }

            [JsonProperty("token_type")]
            public string TokenType { get; set; }

            [JsonProperty("error")]
            public string Error { get; set; }

            [JsonProperty("error_description")]
            public string ErrorDescription { get; set; }
        }

        public partial class LoginPayloadDto
        {
            [JsonProperty("error")]
            public long Error { get; set; }

            [JsonProperty("payload")]
            public PayloadDto Payload { get; set; }

            [JsonProperty("type")]
            public string Type { get; set; }
        }

        public partial class PayloadDto
        {
            [JsonProperty("sig")]
            public string Sig { get; set; }

            [JsonProperty("ts")]
            public long Ts { get; set; }
        }
    }
    #endregion
}
