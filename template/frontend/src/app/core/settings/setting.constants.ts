/** 设置名常量，与后端 `SettingConstant` 逐字一致。 */
export const SETTINGS = {
  display: {
    //#if (IncludeLocalization)
    language: 'Display.Language',
    //#endif
    timeZone: 'Display.TimeZone',
    theme: 'Display.Theme',
  },
  logging: {
    minimumLevel: 'Logging.MinimumLevel',
    requestLogging: 'Logging.RequestLogging',
  },
  telemetry: {
    exportEnabled: 'Telemetry.Export.Enabled',
    exportEndpoint: 'Telemetry.Export.Endpoint',
    exportHeaders: 'Telemetry.Export.Headers',
  },
  //#if (IncludeOperationRecords)
  auditRetention: {
    enabled: 'Audit.RetentionEnabled',
    days: 'Audit.RetentionDays',
  },
  //#endif
  //#if (IncludeNotifications)
  notificationRetention: {
    enabled: 'Notifications.RetentionEnabled',
    readDays: 'Notifications.ReadRetentionDays',
    unreadDays: 'Notifications.UnreadRetentionDays',
  },
  //#endif
  //#if (IncludeNotifications && LocalIdentity)
  /** 通知偏好里由框架定义并锁定开启的必达组合（安全提醒的站内通知）。 */
  notifications: {
    securityInApp: 'Notifications.Security.InApp',
  },
  //#endif
  //#if (LocalIdentity)
  registration: {
    enabled: 'Registration.Enabled',
    //#if (ExternalLogin)
    externalEnabled: 'ExternalRegistration.Enabled',
    //#endif
    captchaExpiryMinutes: 'Registration.CaptchaExpiryMinutes',
    //#if (Email)
    emailCodeExpiryMinutes: 'Registration.EmailCodeExpiryMinutes',
    emailCodeSendIntervalSeconds: 'Registration.EmailCodeSendIntervalSeconds',
    //#endif
  },
  security: {
    recentVerificationEnabled: 'Security.RecentVerification.Enabled',
    recentVerificationWindowMinutes: 'Security.RecentVerification.WindowMinutes',
    lockoutMaxFailedAttempts: 'Security.LockoutMaxFailedAttempts',
    lockoutDurationMinutes: 'Security.LockoutDurationMinutes',
    requireTwoFactor: 'Security.RequireTwoFactor',
    //#if (Email)
    allowEmailTwoFactor: 'Security.AllowEmailTwoFactor',
    //#endif
    rememberDeviceDays: 'Security.RememberDeviceDays',
    allowKeepSignedIn: 'Security.AllowKeepSignedIn',
    sessionIdleTimeoutDays: 'Security.SessionIdleTimeoutDays',
  },
  //#endif
  //#if (Email)
  email: {
    smtpHost: 'Email.SmtpHost',
    smtpPort: 'Email.SmtpPort',
    smtpEnableSsl: 'Email.SmtpEnableSsl',
    smtpUsername: 'Email.SmtpUsername',
    smtpPassword: 'Email.SmtpPassword',
    defaultFromAddress: 'Email.DefaultFromAddress',
    defaultFromName: 'Email.DefaultFromName',
  },
  //#endif
  //#if (ExternalLogin)
  externalLogin: {
    githubEnabled: 'ExternalLogin.Github.Enabled',
    googleEnabled: 'ExternalLogin.Google.Enabled',
  },
  //#endif
  //#if (RemoteTokenAuth)
  serviceConnections: {
    clientSecret: 'ServiceConnections.ClientSecret',
    identityBaseAddress: 'ServiceConnections.Identity.BaseAddress',
  },
  //#endif
} as const;
