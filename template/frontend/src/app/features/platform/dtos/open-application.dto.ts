import { WebAuthnJson } from '../../../shared/dtos/account-security.dto';
import { PagedRequestDto } from '../../../shared/dtos/paged-request.dto';

/** 交互应用的类型；机器客户端（`service`）在单独的页签里维护。 */
export type OpenApplicationType = 'web' | 'native';
export type OpenApplicationClientType = 'public' | 'confidential';

export interface OpenApplicationOutputDto {
  id: string;
  clientId: string;
  displayName?: string;
  displayNames?: Record<string, string>;
  homeUrl?: string | null;
  showInSwitcher?: boolean;
  applicationType: OpenApplicationType;
  clientType: OpenApplicationClientType;
  redirectUris: string[];
  postLogoutRedirectUris: string[];
  permissions: string[];
  requirements: string[];
  settings: Record<string, unknown>;
  properties: Record<string, unknown>;
  clientSecret?: string;
  hasClientSecret: boolean;
  /** 授权是否跟随签发时的登录会话；`null` 表示登记早于该设置，编辑时须明确选择。 */
  sessionBound: boolean | null;
  creationTime: string;
}

export interface CreateOpenApplicationInputDto {
  clientId: string;
  displayName?: string;
  homeUrl?: string | null;
  showInSwitcher?: boolean;
  applicationType: OpenApplicationType;
  clientType: OpenApplicationClientType;
  redirectUris: string[];
  postLogoutRedirectUris: string[];
  permissions: string[];
  requirements: string[];
  sessionBound: boolean;
}

export interface UpdateOpenApplicationInputDto {
  displayName?: string;
  homeUrl?: string | null;
  showInSwitcher?: boolean;
  applicationType: OpenApplicationType;
  clientType: OpenApplicationClientType;
  redirectUris: string[];
  postLogoutRedirectUris: string[];
  permissions: string[];
  requirements: string[];
  sessionBound: boolean;
}

/** 可授予交互应用的 scope（标准 scope 与未停用的服务 API）；授予时的权限值为 `scp:` 加上 name。 */
export interface OpenApplicationScopeOutputDto {
  name: string;
  displayName: string;
}

export interface ResetOpenApplicationSecretOutputDto {
  clientSecret: string;
}

export interface GetOpenApplicationsInputDto extends PagedRequestDto {
  keyword?: string;
  applicationType?: OpenApplicationType;
  clientType?: OpenApplicationClientType;
}

/** 写机器客户端与服务 API 时出示的再认证证明：均可空，一次只出示一种，首次提交不带。 */
export interface ReauthenticationProofInputDto {
  currentPassword?: string | null;
  twoFactorCode?: string | null;
  passkey?: WebAuthnJson | null;
}

/** 机器客户端的类别：内部服务，或只能调用对外开放 API 的外部合作方。 */
export type ServiceClientKind = 'internal' | 'partner';

export interface ServiceClientOutputDto {
  id: string;
  clientId: string;
  displayName: string | null;
  kind: ServiceClientKind;
  /** 已授予的服务 API 名。 */
  scopes: string[];
  /** 是否允许直接调用（client_credentials）。 */
  clientCredentials: boolean;
  tokenExchange: boolean;
  /** 交换目标的服务 API 名，必是 `scopes` 的子集。 */
  exchangeTargets: string[];
  partnerName: string | null;
  partnerContact: string | null;
  partnerNote: string | null;
  /** 以它为所属客户端的服务 API 名；非空时不能删除。 */
  ownedApis: string[];
  creationTime: string | null;
  /** 只在新建时返回一次。 */
  clientSecret?: string | null;
}

export interface UpdateServiceClientInputDto extends ReauthenticationProofInputDto {
  displayName?: string | null;
  scopes: string[];
  clientCredentials: boolean;
  tokenExchange: boolean;
  exchangeTargets: string[];
  partnerName?: string | null;
  partnerContact?: string | null;
  partnerNote?: string | null;
}

export interface CreateServiceClientInputDto extends UpdateServiceClientInputDto {
  clientId: string;
  kind: ServiceClientKind;
}

export interface ServiceApiOutputDto {
  /** scope 名，创建后不可改。 */
  name: string;
  audience: string;
  displayName: string | null;
  ownerClientId: string;
  exchangeTarget: boolean;
  external: boolean;
  disabled: boolean;
  /** 本服务自身的 API，只读。 */
  builtIn: boolean;
}

export interface UpdateServiceApiInputDto extends ReauthenticationProofInputDto {
  displayName?: string | null;
  ownerClientId: string;
  exchangeTarget: boolean;
  external: boolean;
  disabled: boolean;
}

export interface CreateServiceApiInputDto extends ReauthenticationProofInputDto {
  name: string;
  audience: string;
  displayName?: string | null;
  ownerClientId: string;
  exchangeTarget: boolean;
  external: boolean;
}
