namespace Leistd.MultiTenancy.ServiceClient.Stores;

// 远端存储唯一的登记：重复注册据此判定，回源时据此报实际配置键名
internal sealed record RemoteStoreRegistration(string ServiceName, string ConfigSectionPath);
