({
  request: {
    url: (function (base) {
      const site = /^(https:\/\/lacanien\.com(?::443)?)(?:\/[a-z0-9._~/-]*)?$/i.exec(base);
      if (!site) throw new Error("此额度脚本只适用于 Lacanien 的 HTTPS 地址");
      return site[1] + "/v1/usage";
    })("{{baseUrl}}"),
    method: "GET",
    headers: { "Authorization": "Bearer {{apiKey}}" }
  },
  extractor: function (response) {
    const active = response?.is_active ?? response?.isValid ?? true;
    if (active === false || active === 0 || active === "false") {
      return { isValid: false, invalidMessage: "账户或密钥当前不可用" };
    }
    const raw = response?.remaining ?? response?.quota?.remaining ?? response?.balance;
    const value = typeof raw === "string" && /^-?\d+(?:\.\d+)?$/.test(raw.trim())
      ? Number(raw) : raw;
    if (typeof value !== "number" || !Number.isFinite(value)) {
      throw new Error("额度接口未返回有效余额");
    }
    const unit = response?.unit ?? response?.quota?.unit ?? "USD";
    return {
      isValid: true,
      remaining: value,
      unit: typeof unit === "string" && unit.trim() ? unit.trim() : "USD"
    };
  }
})
