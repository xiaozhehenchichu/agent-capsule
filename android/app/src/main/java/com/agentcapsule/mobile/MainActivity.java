package com.agentcapsule.mobile;

import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.webkit.CookieManager;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class MainActivity extends Activity {
    private static final String APP_VERSION = "1.0.0";
    private static final String PREFS_NAME = "agent_capsule_prefs";
    private static final String KEY_SERVER_URL = "server_url";
    private static final String KEY_TOKEN = "pair_token";
    private static final String USB_FALLBACK_URL = "http://127.0.0.1:8765";
    private static final String LAN_TEMPLATE_URL = "http://192.168.1.10:8766";

    private static final int C_BG = Color.parseColor("#0B0D12");
    private static final int C_CARD = Color.parseColor("#181C28");
    private static final int C_WELL = Color.parseColor("#0E1118");
    private static final int C_BD = Color.parseColor("#283044");
    private static final int C_INK = Color.parseColor("#EEF2FB");
    private static final int C_SEC = Color.parseColor("#9AA6BE");
    private static final int C_SUB = Color.parseColor("#68748E");
    private static final int C_AGY = Color.parseColor("#C0A2FF");
    private static final int C_AGY_D = Color.parseColor("#7C5CFC");
    private static final int C_CDX = Color.parseColor("#64CCFF");
    private static final int C_OK = Color.parseColor("#3EE0A2");
    private static final int C_WARN = Color.parseColor("#F7BD56");
    private static final int C_ERR = Color.parseColor("#FF6E82");

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final ExecutorService executor = Executors.newSingleThreadExecutor();

    private SharedPreferences prefs;
    private WebView webView;
    private ScrollView setupOverlay;
    private EditText urlInput;
    private EditText tokenInput;
    private TextView statusLabel;
    private TextView backHint;
    private Button backToConsoleBtn;
    private Button retryBtn;
    private Button connectBtn;

    private volatile boolean pageLoaded = false;
    private volatile boolean connecting = false;
    private volatile String activeBaseUrl = "";
    private long lastBackPressMs = 0L;

    private final Runnable hideHintTask = new Runnable() {
        @Override
        public void run() {
            if (backHint != null) {
                backHint.setVisibility(View.GONE);
            }
        }
    };

    private final class AppBridge {
        @JavascriptInterface
        public void openSettings() {
            mainHandler.post(new Runnable() {
                @Override
                public void run() {
                    showSetupPanel("可随时切换 USB 直连、局域网或异地组网地址", C_SEC);
                }
            });
        }

        @JavascriptInterface
        public String getAppVersion() {
            return APP_VERSION;
        }
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        prefs = getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
        buildUi();
        configureWebView();

        if (!handlePairIntent(getIntent())) {
            String savedUrl = normalizeAndValidateBaseUrl(prefs.getString(KEY_SERVER_URL, ""));
            String savedToken = sanitizeToken(prefs.getString(KEY_TOKEN, ""));
            if (!savedUrl.isEmpty()) {
                urlInput.setText(savedUrl);
                tokenInput.setText(savedToken);
                startAutoConnect(savedUrl, savedToken);
            } else {
                urlInput.setText(USB_FALLBACK_URL);
                showSetupPanel("首次使用：粘贴配对链接，或填写服务器地址与密钥", C_SEC);
            }
        }
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        handlePairIntent(intent);
    }

    @Override
    protected void onPause() {
        super.onPause();
        flushCookies();
    }

    @Override
    protected void onDestroy() {
        mainHandler.removeCallbacks(hideHintTask);
        executor.shutdownNow();
        if (webView != null) {
            webView.stopLoading();
            webView.removeJavascriptInterface("AgentCapsuleApp");
            ViewGroup parent = (ViewGroup) webView.getParent();
            if (parent != null) {
                parent.removeView(webView);
            }
            webView.destroy();
            webView = null;
        }
        super.onDestroy();
    }

    @Override
    public void onBackPressed() {
        if (setupOverlay != null && setupOverlay.getVisibility() == View.VISIBLE) {
            if (pageLoaded) {
                hideSetupPanel();
                return;
            }
            handleExitConfirm();
            return;
        }
        if (webView == null) {
            handleExitConfirm();
            return;
        }
        webView.evaluateJavascript(
                "window.__acHandleBack ? window.__acHandleBack() : false",
                new ValueCallback<String>() {
                    @Override
                    public void onReceiveValue(String value) {
                        if ("true".equals(value)) {
                            return;
                        }
                        if (webView != null && webView.canGoBack()) {
                            webView.goBack();
                            return;
                        }
                        handleExitConfirm();
                    }
                }
        );
    }

    private void handleExitConfirm() {
        long now = System.currentTimeMillis();
        if (now - lastBackPressMs <= 2000L) {
            finish();
            return;
        }
        lastBackPressMs = now;
        if (backHint != null) {
            backHint.setVisibility(View.VISIBLE);
            mainHandler.removeCallbacks(hideHintTask);
            mainHandler.postDelayed(hideHintTask, 2000L);
        }
    }

    private int dp(int value) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, value, getResources().getDisplayMetrics()));
    }

    private GradientDrawable roundRect(int fill, int stroke, int strokeDp, int radiusDp) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(fill);
        if (strokeDp > 0) {
            d.setStroke(dp(strokeDp), stroke);
        }
        d.setCornerRadius(dp(radiusDp));
        return d;
    }

    private GradientDrawable gradientRect(int startColor, int endColor, int radiusDp) {
        GradientDrawable d = new GradientDrawable(
                GradientDrawable.Orientation.TL_BR, new int[]{startColor, endColor});
        d.setCornerRadius(dp(radiusDp));
        return d;
    }

    private void buildUi() {
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(C_BG);
        root.setFitsSystemWindows(true);

        webView = new WebView(this);
        webView.setBackgroundColor(C_BG);
        root.addView(webView, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        setupOverlay = new ScrollView(this);
        setupOverlay.setBackgroundColor(C_BG);
        setupOverlay.setFillViewport(true);

        LinearLayout outer = new LinearLayout(this);
        outer.setOrientation(LinearLayout.VERTICAL);
        outer.setGravity(Gravity.CENTER_VERTICAL);
        outer.setPadding(dp(18), dp(24), dp(18), dp(24));

        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(roundRect(C_CARD, C_BD, 1, 16));
        card.setPadding(dp(18), dp(20), dp(18), dp(20));

        // Header row with capsule badge + title + version
        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);

        TextView badge = new TextView(this);
        badge.setText("AC");
        badge.setTextColor(Color.parseColor("#0B0D12"));
        badge.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        badge.setTypeface(Typeface.DEFAULT_BOLD);
        badge.setGravity(Gravity.CENTER);
        badge.setBackground(gradientRect(C_AGY, C_CDX, 12));
        LinearLayout.LayoutParams badgeLp = new LinearLayout.LayoutParams(dp(40), dp(40));
        badgeLp.rightMargin = dp(12);
        header.addView(badge, badgeLp);

        LinearLayout titleCol = new LinearLayout(this);
        titleCol.setOrientation(LinearLayout.VERTICAL);
        TextView title = new TextView(this);
        title.setText("AgentCapsule 手机控制台");
        title.setTextColor(C_INK);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 18);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        titleCol.addView(title);

        TextView subtitle = new TextView(this);
        subtitle.setText("原生轻量客户端 · v" + APP_VERSION);
        subtitle.setTextColor(C_SEC);
        subtitle.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        titleCol.addView(subtitle);
        header.addView(titleCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        card.addView(header);

        // Paste pair URL button
        Button pasteBtn = makeSecondaryButton("一键粘贴配对链接 (/pair?token=...)");
        LinearLayout.LayoutParams pasteLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        pasteLp.topMargin = dp(16);
        pasteBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                pastePairUrlFromClipboard();
            }
        });
        card.addView(pasteBtn, pasteLp);

        // Quick presets row
        LinearLayout presets = new LinearLayout(this);
        presets.setOrientation(LinearLayout.HORIZONTAL);
        LinearLayout.LayoutParams presetsLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        presetsLp.topMargin = dp(10);

        Button usbBtn = makeChipButton("USB 直连 (127.0.0.1:8765)");
        LinearLayout.LayoutParams usbLp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        usbLp.rightMargin = dp(6);
        usbBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                urlInput.setText(USB_FALLBACK_URL);
                setStatus("已填入 USB 转发地址，请配合 adb reverse tcp:8765 tcp:8765", C_SEC);
            }
        });
        presets.addView(usbBtn, usbLp);

        Button lanBtn = makeChipButton("Wi-Fi 局域网 (:8766)");
        LinearLayout.LayoutParams lanLp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        lanLp.leftMargin = dp(6);
        lanBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                String cur = normalizeAndValidateBaseUrl(urlInput.getText().toString());
                if (!cur.isEmpty() && !cur.contains("127.0.0.1") && !cur.contains("localhost")) {
                    urlInput.setText(cur);
                } else {
                    urlInput.setText(LAN_TEMPLATE_URL);
                }
                setStatus("请将地址改成电脑的局域网 IP（端口 8766）", C_SEC);
            }
        });
        presets.addView(lanBtn, lanLp);
        card.addView(presets, presetsLp);

        // Server URL field
        TextView urlLbl = makeFieldLabel("服务器地址");
        LinearLayout.LayoutParams urlLblLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        urlLblLp.topMargin = dp(16);
        card.addView(urlLbl, urlLblLp);

        urlInput = makeInput("http://192.168.1.10:8766 或 http://127.0.0.1:8765",
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        card.addView(urlInput, makeInputLp());

        // Pairing token field
        TextView tokLbl = makeFieldLabel("配对密钥 (mobile.key)");
        LinearLayout.LayoutParams tokLblLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        tokLblLp.topMargin = dp(12);
        card.addView(tokLbl, tokLblLp);

        tokenInput = makeInput("粘贴 mobile.key 令牌（已配对可留空）",
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);
        card.addView(tokenInput, makeInputLp());

        // Inline status line
        statusLabel = new TextView(this);
        statusLabel.setTextColor(C_SEC);
        statusLabel.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        statusLabel.setPadding(dp(2), dp(12), dp(2), dp(2));
        card.addView(statusLabel);

        // Primary action button
        connectBtn = new Button(this);
        connectBtn.setText("测试并连接");
        connectBtn.setAllCaps(false);
        connectBtn.setTextColor(C_BG);
        connectBtn.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14);
        connectBtn.setTypeface(Typeface.DEFAULT_BOLD);
        connectBtn.setBackground(gradientRect(C_AGY, C_AGY_D, 10));
        connectBtn.setPadding(dp(14), dp(12), dp(14), dp(12));
        LinearLayout.LayoutParams connLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        connLp.topMargin = dp(12);
        connectBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                connectFromInputs();
            }
        });
        card.addView(connectBtn, connLp);

        // Secondary action row (retry / return to console)
        LinearLayout secRow = new LinearLayout(this);
        secRow.setOrientation(LinearLayout.HORIZONTAL);
        LinearLayout.LayoutParams secRowLp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        secRowLp.topMargin = dp(10);

        retryBtn = makeSecondaryButton("重试当前连接");
        LinearLayout.LayoutParams retryLp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        retryLp.rightMargin = dp(5);
        retryBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                connectFromInputs();
            }
        });
        secRow.addView(retryBtn, retryLp);

        backToConsoleBtn = makeSecondaryButton("返回控制台");
        backToConsoleBtn.setVisibility(View.GONE);
        LinearLayout.LayoutParams backLp = new LinearLayout.LayoutParams(
                0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        backLp.leftMargin = dp(5);
        backToConsoleBtn.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                hideSetupPanel();
            }
        });
        secRow.addView(backToConsoleBtn, backLp);
        card.addView(secRow, secRowLp);

        outer.addView(card, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        setupOverlay.addView(outer, new ViewGroup.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        root.addView(setupOverlay, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        // Subtle inline exit hint bar (no modal dialog / no popup)
        backHint = new TextView(this);
        backHint.setText("再按一次返回退出 AgentCapsule");
        backHint.setTextColor(C_INK);
        backHint.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        backHint.setBackground(roundRect(Color.parseColor("#E6181C28"), C_BD, 1, 20));
        backHint.setPadding(dp(16), dp(8), dp(16), dp(8));
        backHint.setVisibility(View.GONE);
        FrameLayout.LayoutParams hintLp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT,
                Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        hintLp.bottomMargin = dp(76);
        root.addView(backHint, hintLp);

        setContentView(root);
    }

    private TextView makeFieldLabel(String text) {
        TextView tv = new TextView(this);
        tv.setText(text);
        tv.setTextColor(C_SEC);
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        tv.setTypeface(Typeface.DEFAULT_BOLD);
        return tv;
    }

    private EditText makeInput(String hint, int inputType) {
        EditText et = new EditText(this);
        et.setHint(hint);
        et.setHintTextColor(C_SUB);
        et.setTextColor(C_INK);
        et.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14);
        et.setSingleLine(true);
        et.setInputType(inputType);
        et.setBackground(roundRect(C_WELL, C_BD, 1, 10));
        et.setPadding(dp(12), dp(11), dp(12), dp(11));
        return et;
    }

    private LinearLayout.LayoutParams makeInputLp() {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(6);
        return lp;
    }

    private Button makeSecondaryButton(String text) {
        Button btn = new Button(this);
        btn.setText(text);
        btn.setAllCaps(false);
        btn.setTextColor(C_INK);
        btn.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12);
        btn.setBackground(roundRect(C_WELL, C_BD, 1, 10));
        btn.setPadding(dp(10), dp(10), dp(10), dp(10));
        return btn;
    }

    private Button makeChipButton(String text) {
        Button btn = new Button(this);
        btn.setText(text);
        btn.setAllCaps(false);
        btn.setTextColor(C_CDX);
        btn.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11);
        btn.setBackground(roundRect(Color.parseColor("#141926"), C_BD, 1, 10));
        btn.setPadding(dp(8), dp(9), dp(8), dp(9));
        return btn;
    }

    private void configureWebView() {
        WebSettings s = webView.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);
        s.setSavePassword(false);
        s.setSupportMultipleWindows(false);
        s.setJavaScriptCanOpenWindowsAutomatically(false);
        s.setCacheMode(WebSettings.LOAD_NO_CACHE);
        s.setUseWideViewPort(true);
        s.setLoadWithOverviewMode(true);
        s.setTextZoom(100);

        CookieManager cm = CookieManager.getInstance();
        cm.setAcceptCookie(true);
        cm.setAcceptThirdPartyCookies(webView, false);

        webView.addJavascriptInterface(new AppBridge(), "AgentCapsuleApp");
        webView.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                Uri uri = request.getUrl();
                if (uri == null || activeBaseUrl.isEmpty()) {
                    return true;
                }
                return !isSameOrigin(uri, activeBaseUrl);
            }

            @Override
            public void onPageFinished(WebView view, String url) {
                super.onPageFinished(view, url);
                if (url != null && !url.startsWith("about:") && !activeBaseUrl.isEmpty()
                        && isSameOrigin(Uri.parse(url), activeBaseUrl)) {
                    pageLoaded = true;
                    flushCookies();
                    hideSetupPanel();
                }
            }

            @Override
            public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                super.onReceivedError(view, request, error);
                if (request != null && request.isForMainFrame()) {
                    String desc = error != null && error.getDescription() != null
                            ? error.getDescription().toString() : "连接中断";
                    showSetupPanel("无法访问当前服务器（" + desc + "），请检查网络或重试", C_ERR);
                }
            }
        });
    }

    private void flushCookies() {
        try {
            CookieManager.getInstance().flush();
        } catch (Throwable ignored) {
        }
    }

    private void showSetupPanel(String message, int color) {
        if (backToConsoleBtn != null) {
            backToConsoleBtn.setVisibility(pageLoaded ? View.VISIBLE : View.GONE);
        }
        setStatus(message, color);
        if (setupOverlay != null) {
            setupOverlay.setVisibility(View.VISIBLE);
        }
    }

    private void hideSetupPanel() {
        if (setupOverlay != null) {
            setupOverlay.setVisibility(View.GONE);
        }
    }

    private void setStatus(String message, int color) {
        if (statusLabel != null) {
            statusLabel.setText(message);
            statusLabel.setTextColor(color);
        }
    }

    private boolean handlePairIntent(Intent intent) {
        if (intent == null) {
            return false;
        }
        String raw = intent.getStringExtra("pair_url");
        if (raw == null || raw.trim().isEmpty()) {
            return false;
        }
        String[] parsed = parsePairUrl(raw.trim());
        if (parsed == null) {
            showSetupPanel("收到的配对链接格式无效", C_ERR);
            return true;
        }
        String baseUrl = parsed[0];
        String token = parsed[1];
        if (!isPrivateOrLoopbackUrl(baseUrl)) {
            showSetupPanel("为安全起见，仅自动接受本机或内网配对链接", C_WARN);
            return true;
        }
        prefs.edit().putString(KEY_SERVER_URL, baseUrl).putString(KEY_TOKEN, token).apply();
        urlInput.setText(baseUrl);
        tokenInput.setText(token);
        connectTarget(baseUrl, token, false);
        return true;
    }

    private void pastePairUrlFromClipboard() {
        ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        if (cm == null || !cm.hasPrimaryClip()) {
            setStatus("剪贴板为空", C_WARN);
            return;
        }
        ClipData clip = cm.getPrimaryClip();
        if (clip == null || clip.getItemCount() == 0 || clip.getItemAt(0).getText() == null) {
            setStatus("剪贴板中未找到文本", C_WARN);
            return;
        }
        String text = clip.getItemAt(0).getText().toString().trim();
        String[] parsed = parsePairUrl(text);
        if (parsed != null) {
            urlInput.setText(parsed[0]);
            if (!parsed[1].isEmpty()) {
                tokenInput.setText(parsed[1]);
            }
            setStatus("已自动解析配对地址与密钥，点击「测试并连接」即可", C_OK);
            return;
        }
        String normalized = normalizeAndValidateBaseUrl(text);
        if (!normalized.isEmpty()) {
            urlInput.setText(normalized);
            setStatus("已填入服务器地址", C_OK);
            return;
        }
        String tok = sanitizeToken(text);
        if (tok.length() >= 16) {
            tokenInput.setText(tok);
            setStatus("已填入配对密钥", C_OK);
            return;
        }
        setStatus("未识别为有效地址或配对链接", C_WARN);
    }

    private void connectFromInputs() {
        String baseUrl = normalizeAndValidateBaseUrl(urlInput.getText().toString());
        if (baseUrl.isEmpty()) {
            setStatus("请输入合法的 http:// 或 https:// 服务器地址", C_ERR);
            return;
        }
        String token = sanitizeToken(tokenInput.getText().toString());
        urlInput.setText(baseUrl);
        tokenInput.setText(token);
        connectTarget(baseUrl, token, false);
    }

    private void startAutoConnect(final String savedUrl, final String savedToken) {
        if (connecting) {
            return;
        }
        connecting = true;
        showSetupPanel("正在探测服务器…", C_SEC);
        executor.execute(new Runnable() {
            @Override
            public void run() {
                String targetUrl = savedUrl;
                boolean reached = probeManifest(savedUrl, 1500);
                boolean switchedToUsb = false;
                if (!reached && !USB_FALLBACK_URL.equals(savedUrl)) {
                    if (probeManifest(USB_FALLBACK_URL, 800)) {
                        targetUrl = USB_FALLBACK_URL;
                        reached = true;
                        switchedToUsb = true;
                    }
                }
                if (!reached) {
                    connecting = false;
                    mainHandler.post(new Runnable() {
                        @Override
                        public void run() {
                            showSetupPanel("无法连接服务器（请确认已开启 LAN 中继或 USB adb reverse）", C_WARN);
                        }
                    });
                    return;
                }
                final String finalUrl = targetUrl;
                final boolean usbNote = switchedToUsb;
                final int authCode = savedToken.isEmpty() ? 200 : verifyToken(finalUrl, savedToken, 2000);
                connecting = false;
                mainHandler.post(new Runnable() {
                    @Override
                    public void run() {
                        if (authCode == 401) {
                            showSetupPanel("配对密钥无效，请重新粘贴 mobile.key", C_ERR);
                            return;
                        }
                        if (authCode == 429) {
                            showSetupPanel("尝试次数过多，请等待 60 秒后重试", C_WARN);
                            return;
                        }
                        if (usbNote) {
                            setStatus("已自动切换 USB 直连通道", C_OK);
                        }
                        openInWebView(finalUrl, savedToken);
                    }
                });
            }
        });
    }

    private void connectTarget(final String baseUrl, final String token, final boolean allowFallback) {
        if (connecting) {
            return;
        }
        connecting = true;
        if (connectBtn != null) {
            connectBtn.setEnabled(false);
        }
        showSetupPanel("正在探测服务器…", C_SEC);
        executor.execute(new Runnable() {
            @Override
            public void run() {
                String chosen = baseUrl;
                boolean ok = probeManifest(baseUrl, 2000);
                if (!ok && allowFallback && !USB_FALLBACK_URL.equals(baseUrl)
                        && probeManifest(USB_FALLBACK_URL, 800)) {
                    chosen = USB_FALLBACK_URL;
                    ok = true;
                }
                if (!ok) {
                    connecting = false;
                    mainHandler.post(new Runnable() {
                        @Override
                        public void run() {
                            if (connectBtn != null) {
                                connectBtn.setEnabled(true);
                            }
                            showSetupPanel("无法连接（请确认开启 LAN 中继或 USB adb reverse）", C_ERR);
                        }
                    });
                    return;
                }
                final int authCode = token.isEmpty() ? 200 : verifyToken(chosen, token, 2500);
                final String finalUrl = chosen;
                connecting = false;
                mainHandler.post(new Runnable() {
                    @Override
                    public void run() {
                        if (connectBtn != null) {
                            connectBtn.setEnabled(true);
                        }
                        if (authCode == 401) {
                            showSetupPanel("配对密钥无效，请核对 mobile.key 令牌", C_ERR);
                            return;
                        }
                        if (authCode == 429) {
                            showSetupPanel("尝试过多，请稍后重试", C_WARN);
                            return;
                        }
                        if (authCode <= 0) {
                            showSetupPanel("服务器校验超时，请重试", C_ERR);
                            return;
                        }
                        prefs.edit().putString(KEY_SERVER_URL, finalUrl).putString(KEY_TOKEN, token).apply();
                        setStatus("连接成功，正在载入控制台…", C_OK);
                        openInWebView(finalUrl, token);
                    }
                });
            }
        });
    }

    private void openInWebView(String baseUrl, String token) {
        activeBaseUrl = baseUrl;
        String target = baseUrl + "/";
        if (token != null && !token.isEmpty()) {
            try {
                target = baseUrl + "/pair?token=" + URLEncoder.encode(token, "UTF-8");
            } catch (Exception ignored) {
                target = baseUrl + "/";
            }
        }
        if (webView != null) {
            webView.loadUrl(target);
        }
    }

    private boolean probeManifest(String baseUrl, int timeoutMs) {
        HttpURLConnection conn = null;
        try {
            URL u = new URL(baseUrl + "/manifest.webmanifest");
            conn = (HttpURLConnection) u.openConnection();
            conn.setRequestMethod("GET");
            conn.setConnectTimeout(timeoutMs);
            conn.setReadTimeout(timeoutMs);
            conn.setInstanceFollowRedirects(false);
            int code = conn.getResponseCode();
            return code == 200;
        } catch (Exception ignored) {
            return false;
        } finally {
            if (conn != null) {
                conn.disconnect();
            }
        }
    }

    private int verifyToken(String baseUrl, String token, int timeoutMs) {
        HttpURLConnection conn = null;
        try {
            URL u = new URL(baseUrl + "/api/state");
            conn = (HttpURLConnection) u.openConnection();
            conn.setRequestMethod("GET");
            conn.setRequestProperty("Authorization", "Bearer " + token);
            conn.setConnectTimeout(timeoutMs);
            conn.setReadTimeout(timeoutMs);
            conn.setInstanceFollowRedirects(false);
            return conn.getResponseCode();
        } catch (Exception ignored) {
            return -1;
        } finally {
            if (conn != null) {
                conn.disconnect();
            }
        }
    }

    private String[] parsePairUrl(String raw) {
        try {
            Uri uri = Uri.parse(raw);
            if (uri == null || uri.getScheme() == null || uri.getHost() == null) {
                return null;
            }
            String scheme = uri.getScheme().toLowerCase(Locale.US);
            if (!"http".equals(scheme) && !"https".equals(scheme)) {
                return null;
            }
            String host = uri.getHost();
            int port = uri.getPort();
            String base = scheme + "://" + host + (port > 0 ? ":" + port : "");
            String normalized = normalizeAndValidateBaseUrl(base);
            if (normalized.isEmpty()) {
                return null;
            }
            String tok = sanitizeToken(uri.getQueryParameter("token"));
            return new String[]{normalized, tok};
        } catch (Exception ignored) {
            return null;
        }
    }

    private String normalizeAndValidateBaseUrl(String raw) {
        if (raw == null) {
            return "";
        }
        String s = raw.trim();
        while (s.endsWith("/")) {
            s = s.substring(0, s.length() - 1);
        }
        if (s.isEmpty()) {
            return "";
        }
        try {
            Uri uri = Uri.parse(s);
            if (uri == null || uri.getScheme() == null || uri.getHost() == null) {
                return "";
            }
            String scheme = uri.getScheme().toLowerCase(Locale.US);
            if (!"http".equals(scheme) && !"https".equals(scheme)) {
                return "";
            }
            if (uri.getUserInfo() != null) {
                return "";
            }
            String host = uri.getHost().toLowerCase(Locale.US);
            if (host.isEmpty() || host.contains(" ")) {
                return "";
            }
            int port = uri.getPort();
            if (port != -1 && (port < 1 || port > 65535)) {
                return "";
            }
            return scheme + "://" + host + (port > 0 ? ":" + port : "");
        } catch (Exception ignored) {
            return "";
        }
    }

    private boolean isPrivateOrLoopbackUrl(String baseUrl) {
        try {
            Uri uri = Uri.parse(baseUrl);
            String host = uri.getHost();
            if (host == null) {
                return false;
            }
            String h = host.toLowerCase(Locale.US);
            if ("localhost".equals(h) || "127.0.0.1".equals(h) || "::1".equals(h)) {
                return true;
            }
            String[] parts = h.split("\\.");
            if (parts.length != 4) {
                return false;
            }
            int a = Integer.parseInt(parts[0]);
            int b = Integer.parseInt(parts[1]);
            int c = Integer.parseInt(parts[2]);
            int d = Integer.parseInt(parts[3]);
            if (a < 0 || a > 255 || b < 0 || b > 255 || c < 0 || c > 255 || d < 0 || d > 255) {
                return false;
            }
            if (a == 127 || a == 10) {
                return true;
            }
            if (a == 192 && b == 168) {
                return true;
            }
            if (a == 172 && b >= 16 && b <= 31) {
                return true;
            }
            if (a == 100 && b >= 64 && b <= 127) {
                return true;
            }
            // Support virtual private mesh LAN ranges (e.g. /8 private overlay)
            return a == 26;
        } catch (Exception ignored) {
            return false;
        }
    }

    private boolean isSameOrigin(Uri target, String baseUrl) {
        try {
            Uri base = Uri.parse(baseUrl);
            String ts = target.getScheme() == null ? "" : target.getScheme().toLowerCase(Locale.US);
            String bs = base.getScheme() == null ? "" : base.getScheme().toLowerCase(Locale.US);
            if (!ts.equals(bs)) {
                return false;
            }
            String th = target.getHost() == null ? "" : target.getHost().toLowerCase(Locale.US);
            String bh = base.getHost() == null ? "" : base.getHost().toLowerCase(Locale.US);
            if (!th.equals(bh)) {
                return false;
            }
            int tp = target.getPort() > 0 ? target.getPort() : ("https".equals(ts) ? 443 : 80);
            int bp = base.getPort() > 0 ? base.getPort() : ("https".equals(bs) ? 443 : 80);
            return tp == bp;
        } catch (Exception ignored) {
            return false;
        }
    }

    private String sanitizeToken(String raw) {
        if (raw == null) {
            return "";
        }
        return raw.replaceAll("[\\s\\p{Cntrl}]+", "");
    }
}
