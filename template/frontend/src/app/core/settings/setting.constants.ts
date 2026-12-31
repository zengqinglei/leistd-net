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
  //#if (IncludeNotifications)
  /** 页面内提醒方式（用户级）。类型与渠道组合的设置由框架按登记生成，前端按名称解析、不在这里列出。 */
  notificationAlerts: {
    sound: 'Notifications.Alerts.Sound',
    desktop: 'Notifications.Alerts.Desktop',
  },
  //#endif
  //#if (IncludeNotifications && Email)
  /** 邮件渠道的总开关。 */
  notificationEmailChannel: 'Notifications.Channels.Email',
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
