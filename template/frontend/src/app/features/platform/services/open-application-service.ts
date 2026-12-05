import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

import { PagedResultDto } from '../../../shared/dtos/paged-result.dto';
import {
  CreateOpenApplicationInputDto,
  CreateServiceApiInputDto,
  CreateServiceClientInputDto,
  GetOpenApplicationsInputDto,
  OpenApplicationOutputDto,
  OpenApplicationScopeOutputDto,
  ReauthenticationProofInputDto,
  ResetOpenApplicationSecretOutputDto,
  ServiceApiOutputDto,
  ServiceClientOutputDto,
  UpdateOpenApplicationInputDto,
  UpdateServiceApiInputDto,
  UpdateServiceClientInputDto,
} from '../dtos/open-application.dto';

@Injectable({
  providedIn: 'root',
})
export class OpenApplicationService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/v1/open-applications';

  getOpenApplications(
    input?: GetOpenApplicationsInputDto,
  ): Observable<PagedResultDto<OpenApplicationOutputDto>> {
    let params = new HttpParams();

    if (input?.offset !== undefined) {
      params = params.set('offset', input.offset.toString());
    }
    if (input?.limit !== undefined) {
      params = params.set('limit', input.limit.toString());
    }
    if (input?.keyword) {
      params = params.set('keyword', input.keyword);
    }
    if (input?.applicationType) {
      params = params.set('applicationType', input.applicationType);
    }
    if (input?.clientType) {
      params = params.set('clientType', input.clientType);
    }
    if (input?.sorting) {
      params = params.set('sorting', input.sorting);
    }

    return this.http.get<PagedResultDto<OpenApplicationOutputDto>>(this.baseUrl, { params });
  }

  getScopes(): Observable<OpenApplicationScopeOutputDto[]> {
    return this.http.get<OpenApplicationScopeOutputDto[]>(`${this.baseUrl}/scopes`);
  }

  getOpenApplication(id: string): Observable<OpenApplicationOutputDto> {
    return this.http.get<OpenApplicationOutputDto>(`${this.baseUrl}/${id}`);
  }

  createOpenApplication(data: CreateOpenApplicationInputDto): Observable<OpenApplicationOutputDto> {
    return this.http.post<OpenApplicationOutputDto>(this.baseUrl, data);
  }

  updateOpenApplication(
    id: string,
    data: UpdateOpenApplicationInputDto,
  ): Observable<OpenApplicationOutputDto> {
    return this.http.put<OpenApplicationOutputDto>(`${this.baseUrl}/${id}`, data);
  }

  deleteOpenApplication(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${id}`);
  }

  resetSecret(id: string): Observable<ResetOpenApplicationSecretOutputDto> {
    return this.http.post<ResetOpenApplicationSecretOutputDto>(
      `${this.baseUrl}/${id}/reset-secret`,
      {},
    );
  }

  // 机器客户端与服务 API：列表全量返回，由页面过滤；写请求都带再认证证明（首次不带）。

  getServiceClients(): Observable<ServiceClientOutputDto[]> {
    return this.http.get<ServiceClientOutputDto[]>(`${this.baseUrl}/service-clients`);
  }

  getServiceClient(id: string): Observable<ServiceClientOutputDto> {
    return this.http.get<ServiceClientOutputDto>(`${this.baseUrl}/service-clients/${id}`);
  }

  createServiceClient(data: CreateServiceClientInputDto): Observable<ServiceClientOutputDto> {
    return this.http.post<ServiceClientOutputDto>(`${this.baseUrl}/service-clients`, data);
  }

  updateServiceClient(
    id: string,
    data: UpdateServiceClientInputDto,
  ): Observable<ServiceClientOutputDto> {
    return this.http.put<ServiceClientOutputDto>(`${this.baseUrl}/service-clients/${id}`, data);
  }

  resetServiceClientSecret(
    id: string,
    proof: ReauthenticationProofInputDto,
  ): Observable<ResetOpenApplicationSecretOutputDto> {
    return this.http.post<ResetOpenApplicationSecretOutputDto>(
      `${this.baseUrl}/service-clients/${id}/reset-secret`,
      proof,
    );
  }

  deleteServiceClient(id: string, proof: ReauthenticationProofInputDto): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/service-clients/${id}`, { body: proof });
  }

  getServiceApis(): Observable<ServiceApiOutputDto[]> {
    return this.http.get<ServiceApiOutputDto[]>(`${this.baseUrl}/service-apis`);
  }

  createServiceApi(data: CreateServiceApiInputDto): Observable<ServiceApiOutputDto> {
    return this.http.post<ServiceApiOutputDto>(`${this.baseUrl}/service-apis`, data);
  }

  updateServiceApi(name: string, data: UpdateServiceApiInputDto): Observable<ServiceApiOutputDto> {
    return this.http.put<ServiceApiOutputDto>(
      `${this.baseUrl}/service-apis/${encodeURIComponent(name)}`,
      data,
    );
  }
}
