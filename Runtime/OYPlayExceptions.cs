using System;

namespace OYPlay
{
    /// <summary>OY-Play SDK 异常基类。</summary>
    public class OYPlayException : Exception
    {
        public OYPlayException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// 平台返回的非成功响应（HTTP 非 2xx 或信封 code != 1）。
    /// 携带 HTTP 状态码与平台 message，便于按协议「4.3」分类处理。
    /// </summary>
    public sealed class OYPlayHttpException : OYPlayException
    {
        /// <summary>HTTP 状态码；0 表示请求未能发出或网络失败。</summary>
        public int StatusCode { get; }

        /// <summary>平台返回的机器可读错误码（可能为空字符串）。</summary>
        public string ErrorCode { get; }

        public OYPlayHttpException(int statusCode, string message, string errorCode = null)
            : base(message)
        {
            StatusCode = statusCode;
            ErrorCode = errorCode ?? string.Empty;
        }
    }
}
